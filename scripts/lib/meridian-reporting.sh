#!/usr/bin/env bash
# ── meridian reporting — sourced by scripts/test.sh ──────────────────────────
#
# Meridian implements the ReportPortal v5 API, so the official ReportPortal VSTest
# logger (ReportPortal.VSTest.TestLogger, referenced by the test projects) streams
# each run as it happens. Everything it needs arrives as RP_* ENVIRONMENT VARIABLES,
# which the logger reads itself. There is no Mise code on the write path.
#
# Adapted from Forge's scripts/lib/meridian-reporting.sh, trimmed to what Mise needs.
# The issue numbers quoted below (#517, #530, #542, #553, #855, #906, #930, #932,
# #947, #951, #1167, #1154, meridian#1597) are Forge's/Meridian's: the measurements
# behind each guard live there, not here.
#
# What is kept, and why it is not optional:
#   * SHIPPING IS MANDATORY. A machine without credentials fails fast, before any
#     tier runs. The only way past is MERIDIAN_REPORTING_OFF=1, and a run with it set
#     has NO VERDICT, by definition.
#   * CREDENTIALS VIA ENVIRONMENT ONLY. Never `--logger "ReportPortal;Server.ApiKey=…"`
#     and never `curl -H "Authorization: …"`: both put the key in argv, readable by
#     every user on the box via `ps`. curl gets it over stdin (-K -), python reads it
#     from os.environ.
#   * ReportPortal_Server_* CONFLICTS ARE REFUSED (Forge #517). The logger's other
#     spelling of its config OVERRIDES RP_SERVER_*. If it points elsewhere, the
#     logger writes to one place while this file reads from another, and every
#     verdict comes back NO VERDICT with both sides looking healthy.
#   * MSBUILDDISABLENODEREUSE=1 (Forge #560). A reused MSBuild node can hand a test
#     run another checkout's assembly. Directory.Build.rsp covers bare builds.
#   * SUT-SHA ATTRIBUTION. `meridian.git.sut-sha` (HYPHEN; the dotted spelling is
#     silently ignored) on every launch, and read BACK from Meridian for the verdict.
#   * THE VERDICT IS READ BACK FROM MERIDIAN. Not a .trx, not a console line, not an
#     exit code. Anything that is not a settled Meridian answer is NO VERDICT.
#
# What is dropped from Forge: claim tickets / verdict.sh late collection, the
# per-tier cross-tier budget, .trx/Playwright dispatch cross-checks (replaced by the
# Meridian-side selected-count check), host CPU/socket sampling in the flush
# watchdog, the load warning, the partial-filter attribute, the Aborted-but-whole
# owner ruling, and the COMPLETED_WITH_FAULTS downgrade (it needs the .trx count).

RP_LOGGER=()
RP_ATTRIBUTES_BASE=""
MERIDIAN_VERDICT_TIERS=()

export MSBUILDDISABLENODEREUSE=1

# Meridian sits behind Cloudflare, which bans the default Python-urllib User-Agent
# with a 403 "error code: 1010" that reads like an auth failure and is not (#947).
MERIDIAN_UA="mise-test/1.0 (+scripts/lib/meridian-reporting.sh)"

# ── credentials from an env file: the CREDENTIALS and nothing else ───────────
#
# Lookup order: $MISE_MERIDIAN_ENV (explicit, must exist), ~/.config/mise/meridian.env,
# then ~/.config/forge/meridian.env (this machine's existing credential file).
#
# ONLY MERIDIAN_RP_BASE_URL, MERIDIAN_API_KEY and MERIDIAN_RP_LAN_URL are imported,
# and a value already in the caller's environment wins. The file is sourced in a
# clean child shell, so nothing else in it reaches this process. This matters:
# Forge's file also exports MERIDIAN_PROJECT="forge" and
# MERIDIAN_ENVIRONMENT="Forge-Local", and sourcing it wholesale would file every Mise
# run under Forge's project. Target selection (MERIDIAN_PROJECT /
# MERIDIAN_ENVIRONMENT) is therefore taken only from the caller's own environment.
meridian_load_env() {
  local file=""
  if [ -n "${MISE_MERIDIAN_ENV:-}" ]; then
    if [ ! -r "$MISE_MERIDIAN_ENV" ]; then
      printf '\033[31m● MISE_MERIDIAN_ENV=%s is not readable\033[0m\n' "$MISE_MERIDIAN_ENV" >&2
      return 1
    fi
    file="$MISE_MERIDIAN_ENV"
  else
    local candidate
    for candidate in "$HOME/.config/mise/meridian.env" "$HOME/.config/forge/meridian.env"; do
      if [ -r "$candidate" ]; then file="$candidate"; break; fi
    done
  fi
  [ -z "$file" ] && return 0

  local name value ignored=""
  # The child prints NAME\0VALUE\0 pairs on a pipe (printf is a builtin: no argv
  # exposure) plus "#IGNORED\0<names>\0" for anything relevant it declined to pass.
  while IFS= read -r -d '' name && IFS= read -r -d '' value; do
    case "$name" in
      MERIDIAN_RP_BASE_URL|MERIDIAN_API_KEY|MERIDIAN_RP_LAN_URL)
        if [ -z "${!name:-}" ]; then export "$name=$value"; fi ;;
      '#IGNORED') ignored="$value" ;;
    esac
  done < <(env -i HOME="$HOME" PATH="$PATH" bash -c '
      set -a; . "$1" >/dev/null 2>&1; set +a
      for n in MERIDIAN_RP_BASE_URL MERIDIAN_API_KEY MERIDIAN_RP_LAN_URL; do
        [ -n "${!n:-}" ] && printf "%s\0%s\0" "$n" "${!n}"
      done
      ign=""
      for n in $(compgen -e); do
        case "$n" in
          MERIDIAN_RP_BASE_URL|MERIDIAN_API_KEY|MERIDIAN_RP_LAN_URL) ;;
          MERIDIAN_*|ReportPortal_*|RP_*) ign="$ign $n" ;;
        esac
      done
      printf "%s\0%s\0" "#IGNORED" "${ign# }"' _ "$file")

  printf '\033[36m● meridian credentials\033[0m from %s (credentials only)\n' "$file"
  if [ -n "$ignored" ]; then
    printf '  ignored from that file: %s — set these in your own environment if you mean them.\n' "$ignored"
  fi
}

configure_meridian() {
  # THE OPT-OUT WINS, whether or not credentials are present (Forge #1167): an
  # opted-out run must not stream a launch that reads as a verdict for its sha.
  if [ -n "${MERIDIAN_REPORTING_OFF:-}" ]; then
    printf '\033[33m○ meridian reporting OFF\033[0m — MERIDIAN_REPORTING_OFF is set; this run will NOT be shipped\n'
    printf '  and therefore has NO VERDICT.\n'
    unset MERIDIAN_RP_BASE_URL MERIDIAN_API_KEY MERIDIAN_RP_LAN_URL
    RP_LOGGER=()
    return 0
  fi
  if [ -z "${MERIDIAN_RP_BASE_URL:-}" ] || [ -z "${MERIDIAN_API_KEY:-}" ]; then
    printf '\033[31m● meridian reporting is MANDATORY\033[0m — results must ship to meridian.\n' >&2
    printf '  Missing:' >&2
    [ -z "${MERIDIAN_RP_BASE_URL:-}" ] && printf ' MERIDIAN_RP_BASE_URL' >&2
    [ -z "${MERIDIAN_API_KEY:-}" ] && printf ' MERIDIAN_API_KEY' >&2
    printf '\n  Fix: create ~/.config/mise/meridian.env (or point MISE_MERIDIAN_ENV at one) that\n' >&2
    printf '  exports MERIDIAN_RP_BASE_URL and MERIDIAN_API_KEY, or set MERIDIAN_REPORTING_OFF=1\n' >&2
    printf '  to run without shipping (the run then has NO VERDICT).\n' >&2
    return 1
  fi

  # Same-LAN shortcut: when set, it REPLACES the base URL for the agent, the probe and
  # the verdict reader alike, so the write side and the read side cannot diverge.
  if [ -n "${MERIDIAN_RP_LAN_URL:-}" ]; then
    export MERIDIAN_RP_BASE_URL="$MERIDIAN_RP_LAN_URL"
  fi

  local branch runner sha short repo
  branch="$(git rev-parse --abbrev-ref HEAD 2>/dev/null || echo unknown)"
  sha="${SHA:-$(git rev-parse HEAD)}"
  short="${SHORT:-$(git rev-parse --short HEAD)}"
  repo="${REPO:-skywalkerisnull/mise}"
  runner="local"
  [ -n "${CI:-}" ] && runner="ci"

  # PROJECT vs ENVIRONMENT. The RP URL's {projectName} segment is only a FALLBACK
  # for Project attribution (matched against Project names, case-insensitive); it
  # never names the Environment and never creates anything. `meridian.project`
  # attributes the run; `meridian.environment` alone selects the Environment, and
  # WITHOUT it the launch is accepted but never projected into a TestExecution.
  # One variable feeds both the write target and the read target, so they agree
  # structurally (Meridian cannot confirm a project name over this surface:
  # every read returns the same for a real project and an invented one).
  # A FOREIGN TARGET IS NEVER USED. On this machine ~/.bashrc sources Forge's env
  # file, so every shell carries MERIDIAN_PROJECT=forge and
  # MERIDIAN_ENVIRONMENT=Forge-Local. Honouring them would file every Mise run in
  # Forge's history under Forge's name, and there is no case where that is right.
  # So a value naming another repo (forge / meridian) is IGNORED, out loud, and the
  # Mise default is used instead. Any other value is a deliberate override and wins.
  local project_req="${MERIDIAN_PROJECT:-}" env_req="${MERIDIAN_ENVIRONMENT:-}"
  case "$(printf '%s' "$project_req" | tr '[:upper:]' '[:lower:]')" in
    forge|meridian)
      printf '\033[33m! ignoring MERIDIAN_PROJECT=%s\033[0m — another repo'"'"'s project (leaked from its env file);\n' "$project_req" >&2
      printf '  using mise. Set MERIDIAN_PROJECT to a Mise project to override deliberately.\n' >&2
      project_req="" ;;
  esac
  case "$(printf '%s' "$env_req" | tr '[:upper:]' '[:lower:]')" in
    forge-*|meridian-*)
      printf '\033[33m! ignoring MERIDIAN_ENVIRONMENT=%s\033[0m — another repo'"'"'s environment (leaked from its env file).\n' "$env_req" >&2
      env_req="" ;;
  esac

  export RP_SERVER_URL="$MERIDIAN_RP_BASE_URL"
  export RP_SERVER_PROJECT="${project_req:-mise}"
  export RP_SERVER_APIKEY="$MERIDIAN_API_KEY"
  # The verdict reader resolves the project from RP_SERVER_PROJECT first; keep the
  # raw variable consistent too, so nothing downstream can read the leaked value.
  export MERIDIAN_PROJECT="$RP_SERVER_PROJECT"

  # Environments are auto-provisioned (Advisory) from an unrecognised name, so a
  # typo creates junk: keep this a stable human name.
  local environment
  if [ -n "$env_req" ]; then
    environment="$env_req"
  elif [ -n "${CI:-}" ]; then
    environment="Mise-CI"
  else
    environment="Mise-Local"
  fi
  export MERIDIAN_ENVIRONMENT="$environment"

  # ── ReportPortal_Server_* REFUSES RATHER THAN WARNS (Forge #517) ─────────────
  # A differing value means the logger writes somewhere this file never reads:
  # every tier ships fine and every verdict is NO VERDICT. A matching value is
  # unset anyway, so a later edit to whatever set it cannot redirect writes.
  # Authentication_Uuid is an entirely different credential that cannot be
  # compared against ours, so its mere presence is a conflict.
  local native native_value native_conflict=0 native_names=""
  for native in ReportPortal_Server_Url ReportPortal_Server_Project ReportPortal_Server_ApiKey ReportPortal_Server_Authentication_Uuid; do
    native_value="${!native:-}"
    [ -z "$native_value" ] && continue
    native_names="$native_names $native"
    case "$native" in
      ReportPortal_Server_Project) [ "$native_value" != "$RP_SERVER_PROJECT" ] && native_conflict=1 ;;
      ReportPortal_Server_Url)     [ "${native_value%/}" != "${RP_SERVER_URL%/}" ] && native_conflict=1 ;;
      ReportPortal_Server_ApiKey)  [ "$native_value" != "$RP_SERVER_APIKEY" ] && native_conflict=1 ;;
      ReportPortal_Server_Authentication_Uuid) native_conflict=1 ;;
    esac
  done
  if [ -n "$native_names" ]; then
    if [ "$native_conflict" = "1" ]; then
      printf '\033[31m● the reporting agent is configured to ship SOMEWHERE ELSE\033[0m\n' >&2
      printf '  Set in this environment, and they OVERRIDE what this wrapper exports:%s\n' "$native_names" >&2
      printf '  (values not shown; one may be a credential). This wrapper writes to project %s\n' "'$RP_SERVER_PROJECT'" >&2
      printf '  at %s and reads back from the same place; with these in force the agent writes\n' "$RP_SERVER_URL" >&2
      printf '  elsewhere and every verdict is NO VERDICT. Unset them, or stop sourcing the env\n' >&2
      printf '  file that sets them (e.g. ~/.config/meridian/tier-streaming.env is Meridian'"'"'s, not Mise'"'"'s).\n' >&2
      return 1
    fi
    printf '\033[33m! unsetting the agent'"'"'s native config variables\033[0m —%s (they agree today;\n' "$native_names" >&2
    printf '  unset so a later edit cannot silently redirect the write target).\n' >&2
  fi
  unset ReportPortal_Server_Url ReportPortal_Server_Project ReportPortal_Server_ApiKey \
        ReportPortal_Server_Authentication_Uuid

  # ── pre-flight probe, BEFORE any tier (Forge #542) ───────────────────────────
  # Proves Meridian ANSWERS; proves nothing about the project name (meridian#1597).
  # Retries, because a blip and a dead host deserve opposite responses. The key goes
  # to curl over STDIN via -K, never on the command line (#930).
  if command -v curl >/dev/null 2>&1; then
    local probe_seconds="${MERIDIAN_PROBE_TIMEOUT:-10}" probe_attempts="${MERIDIAN_PROBE_ATTEMPTS:-3}"
    local probe_gap="${MERIDIAN_PROBE_GAP:-2}" probe_url probe_ok=0 probe_n=1 probe_rc probe_code probe_report=""
    local key_escaped="${MERIDIAN_API_KEY//\\/\\\\}"
    key_escaped="${key_escaped//\"/\\\"}"
    probe_url="${MERIDIAN_RP_BASE_URL%/}/${RP_SERVER_PROJECT}/launch?page.size=1"
    while [ "$probe_n" -le "$probe_attempts" ]; do
      probe_code="$(printf 'silent\nmax-time = %s\nwrite-out = "%%{http_code}"\noutput = "/dev/null"\nuser-agent = "%s"\nheader = "Authorization: Bearer %s"\nurl = "%s"\n' \
          "$probe_seconds" "$MERIDIAN_UA" "$key_escaped" "$probe_url" | curl -K - 2>/dev/null)"
      probe_rc=$?
      if [ "$probe_rc" -eq 0 ]; then
        case "$probe_code" in
          2??) probe_ok=1; break ;;
          401|403)
            printf '\033[31m● meridian rejected the credential\033[0m — HTTP %s from %s.\n' "$probe_code" "$probe_url" >&2
            printf '  Waiting will not fix this. Check MERIDIAN_API_KEY (a bare "error code: 10NN" 403 is\n' >&2
            printf '  Cloudflare, not Meridian). Nothing ran.\n' >&2
            return 1 ;;
          *) probe_report="$probe_report attempt $probe_n: HTTP $probe_code;" ;;
        esac
      else
        case "$probe_rc" in
          6)  probe_report="$probe_report attempt $probe_n: DNS failure (curl 6);" ;;
          7)  probe_report="$probe_report attempt $probe_n: connection refused (curl 7);" ;;
          28) probe_report="$probe_report attempt $probe_n: no response within ${probe_seconds}s (curl 28);" ;;
          *)  probe_report="$probe_report attempt $probe_n: failed (curl $probe_rc);" ;;
        esac
      fi
      probe_n=$((probe_n + 1))
      [ "$probe_n" -le "$probe_attempts" ] && sleep "$probe_gap"
    done
    if [ "$probe_ok" -ne 1 ]; then
      printf '\033[31m● could not reach meridian\033[0m — %s\n' "${probe_report# }" >&2
      printf '  against %s. Shipping is mandatory, so no tier runs: results would go nowhere.\n' "$probe_url" >&2
      printf '  Knobs: MERIDIAN_PROBE_TIMEOUT / _ATTEMPTS / _GAP. Or MERIDIAN_REPORTING_OFF=1 (NO VERDICT).\n' >&2
      return 1
    fi
    if [ "$probe_n" -gt 1 ]; then
      printf '\033[33m! meridian probe needed %d attempts\033[0m — earlier:%s\n' "$probe_n" "$probe_report" >&2
    fi
  fi

  # Reachability is established, so these bound a SLOW answer, not a silent one.
  # 120s and three exponential attempts (Forge #448/#553): a short timeout turns a
  # slow-but-successful POST into a duplicate item or a lost outcome. The status
  # list must be non-null or a 5xx/429 from Meridian gets ZERO retries.
  export RP_SERVER_TIMEOUT="${MERIDIAN_RP_TIMEOUT:-120}"
  export RP_SERVER_RETRY_STRATEGY="${MERIDIAN_RP_RETRY_STRATEGY:-exponential}"
  export RP_SERVER_RETRY_MAXATTEMPTS="${MERIDIAN_RP_RETRY_MAXATTEMPTS:-3}"
  export RP_SERVER_RETRY_HTTPSTATUSCODES="${MERIDIAN_RP_RETRY_HTTPSTATUSCODES:-429;500;502;503;504}"
  if [ "$RP_SERVER_RETRY_STRATEGY" = "linear" ]; then
    export RP_SERVER_RETRY_DELAY="${MERIDIAN_RP_RETRY_DELAY:-1000}"
  fi

  # Launch attributes. meridian.environment (selects the Environment; without it
  # the launch is never projected), meridian.project (attribution), and
  # meridian.git.sut-sha (HYPHEN) are load-bearing and fail SILENTLY when wrong.
  RP_ATTRIBUTES_BASE="meridian.project:$RP_SERVER_PROJECT;meridian.environment:$environment;repo:$repo;meridian.git.sut-sha:$sha;branch:$branch;runner:$runner"

  RP_LOGGER=(--logger ReportPortal)
  printf '\033[36m● meridian reporting on\033[0m — project %s, environment %s, %s, %s\n' \
    "$RP_SERVER_PROJECT" "$environment" "$short" "$runner"
}

# RP_LAUNCH_ATTRIBUTES for one tier.   $1 suite name   $2 optional selected count
# The selected count rides the launch-START attributes, the only placement Meridian
# reads it from (Forge #951); anything but a positive integer is omitted (absent),
# never declared as 0.
meridian_launch_attributes() {
  local suite="$1" selected="${2:-}"
  printf '%s;meridian.test.suite-name:%s' "$RP_ATTRIBUTES_BASE" "$suite"
  case "$selected" in
    ''|0*|*[!0-9]*) ;;
    *) printf ';meridian.run.selected-count:%s' "$selected" ;;
  esac
}

# How many tests the runner WILL report, from a discovery pass on an already-built
# project. A floor, never an overshoot (a non-serializable theory is discovered once
# and runs once per row). Prints NOTHING when it cannot vouch for a count.
#   $1 project path (csproj or dir)
meridian_selected_count() {
  local project="$1" out
  out="$(dotnet test "$project" --no-build --nologo -v q --list-tests 2>/dev/null)" || return 0
  printf '%s\n' "$out" | awk '
    /^The following Tests are available:[[:space:]]*$/ { seen = 1; inlist = 1; next }
    inlist && /^    [^[:space:]]/ { n++; next }
    { inlist = 0 }
    END { if (seen && n > 0) print n }'
}

# ── the post-test flush bound (Forge #530) ────────────────────────────────────
#
# The ReportPortal logger has been observed to wedge the test host AFTER the tests
# finished (complete .trx on disk, host never exits). So the test command runs in
# its own session and a watchdog watches the .trx: while it is absent or unfinished
# the tests are still running and NO bound applies. Once it is complete, the logger
# gets MERIDIAN_FLUSH_TIMEOUT seconds (default 600), extended in
# MERIDIAN_FLUSH_STALL steps (default 180) for as long as Meridian's item count for
# this launch keeps moving, up to MERIDIAN_FLUSH_HARD_CAP (default 2x the bound).
# A live-but-slow flush keeps going; a deadlock is killed. On a kill the process
# group dies and this returns 97. The .trx is then LEFT at .ci-trx/<tier>.trx, the
# standing signal for "streamed incompletely", and the tier cannot be PASS.
#   $1 the .trx this command will write   $2 tier   $3 epoch the run started   $4.. the command
meridian_run_bounded() {
  local trx="$1" tier="$2" tier_start="$3"; shift 3
  local marker="${trx}.flush-timeout" pid wpid rc
  rm -f "$trx" "$marker" 2>/dev/null
  mkdir -p "$(dirname "$trx")" 2>/dev/null

  if ! command -v setsid >/dev/null 2>&1; then
    printf '\033[33m! setsid not found — the post-test flush is UNBOUNDED for this run.\033[0m\n' >&2
    "$@"
    return $?
  fi

  setsid "$@" &
  pid=$!
  # The test host is in its own session, so a terminal Ctrl-C would not reach it.
  # shellcheck disable=SC2064  # expand $pid now, on purpose
  trap "kill -TERM -- -$pid 2>/dev/null; exit 130" INT TERM

  (
    bound="${MERIDIAN_FLUSH_TIMEOUT:-600}"
    stall="${MERIDIAN_FLUSH_STALL:-180}"
    hard_cap="${MERIDIAN_FLUSH_HARD_CAP:-$((bound * 2))}"
    poll="${MERIDIAN_FLUSH_POLL:-15}"
    can_observe=0
    if [ -n "${MERIDIAN_RP_BASE_URL:-}" ] && [ -n "${MERIDIAN_API_KEY:-}" ] \
       && command -v python3 >/dev/null 2>&1; then
      can_observe=1
    fi
    done_at="" deadline=0 last_change=0 last_poll=0 last_sig="" launch_id=""
    while kill -0 "$pid" 2>/dev/null; do
      sleep 2
      now="$(date +%s)"
      if [ -z "$done_at" ]; then
        if [ -f "$trx" ] && tail -c 8192 "$trx" 2>/dev/null | grep -q '</TestRun>'; then
          done_at="$now"; deadline=$((now + bound)); last_change="$now"
          printf '\033[36m● tests finished; waiting on the ReportPortal logger to flush to meridian\033[0m (bound %ss%s)\n' \
            "$bound" "$([ "$can_observe" -eq 1 ] && echo ', extended while meridian shows progress')"
        fi
        continue
      fi
      if [ "$can_observe" -eq 1 ] && [ $((now - last_poll)) -ge "$poll" ]; then
        last_poll="$now"
        sig="$(MERIDIAN_MODE=progress MERIDIAN_TIER="$tier" MERIDIAN_AFTER="$tier_start" \
               SHA="${SHA:-$(git rev-parse HEAD)}" MERIDIAN_LAUNCH_ID="$launch_id" python3 -I -c "$MERIDIAN_PY" 2>/dev/null)"
        case "$sig" in
          launch=*)
            launch_id="${sig#launch=}"; launch_id="${launch_id%% *}"
            if [ "$sig" != "$last_sig" ]; then last_sig="$sig"; last_change="$now"; fi ;;
        esac
      fi
      if [ "$now" -ge "$deadline" ]; then
        if [ "$can_observe" -eq 1 ] && [ "$now" -lt $((done_at + hard_cap)) ] \
           && [ $((now - last_change)) -lt "$stall" ]; then
          deadline=$((now + stall))
          [ "$deadline" -gt $((done_at + hard_cap)) ] && deadline=$((done_at + hard_cap))
          continue
        fi
        if [ "$can_observe" -eq 1 ] && [ $((now - last_change)) -lt "$stall" ]; then
          reason="still advancing (${last_sig:-no launch seen}) when the ${hard_cap}s hard cap expired"
        elif [ "$can_observe" -eq 1 ]; then
          reason="no change in meridian's item count for mise-$tier for ${stall}s (last: ${last_sig:-no launch ever appeared})"
        else
          reason="no progress signal available; flat ${bound}s bound expired"
        fi
        printf '%s\n' "$reason" > "$marker" 2>/dev/null || touch "$marker"
        kill -TERM -- "-$pid" 2>/dev/null
        sleep 5
        kill -KILL -- "-$pid" 2>/dev/null
        exit 0
      fi
    done
  ) &
  wpid=$!

  wait "$pid"
  rc=$?
  trap - INT TERM
  kill "$wpid" 2>/dev/null
  wait "$wpid" 2>/dev/null

  if [ -f "$marker" ]; then
    printf '\n\033[31m✗ the test host did not exit after the tests finished — %s\033[0m\n' "$(cat "$marker" 2>/dev/null)"
    printf '  A POST-TEST hang in the ReportPortal logger flush (Forge #530). The process group was\n'
    printf '  killed. Shipping is unverified, so this tier cannot be PASS; the verdict block still\n'
    printf '  reports what meridian holds.\n'
    rm -f "$marker"
    return 97
  fi
  return "$rc"
}

# ── the verdict ───────────────────────────────────────────────────────────────
#
# Record what a tier did, at the moment it starts.
#   $1 tier (the launch is named mise-$1)   $2 suite name   $3 epoch the run started
#   $4 state: ran | flush-killed | build-failed | not-run    $5 optional note
meridian_verdict_track() {
  MERIDIAN_VERDICT_TIERS+=("$1|$2|$3|$4|${5:-}")
}

# Print a VERDICT block that needs no network: nothing shipped, so there is nothing
# to read. Used when configuration refused to start.   $1 tier label   $2 reason
meridian_no_verdict_block() {
  printf '\n===== VERDICT (from Meridian) =====\n'
  printf 'tier: %s\n' "$1"
  printf 'launch: -\n'
  printf 'meridian.git.sut-sha: -\n'
  printf 'results: none (nothing was shipped to meridian)\n'
  printf 'reason: %s\n' "$2"
  printf 'RESULT: NO VERDICT\n'
  printf '===================================\n'
}

# One VERDICT block per tracked tier.  0 = every tier PASS, 1 = some FAIL,
# 2 = some NO VERDICT (outranks FAIL for the exit code; both are non-zero).
meridian_verdicts() {
  local spec tier
  [ ${#MERIDIAN_VERDICT_TIERS[@]} -eq 0 ] && return 2
  if [ -z "${MERIDIAN_RP_BASE_URL:-}" ] || [ -z "${MERIDIAN_API_KEY:-}" ]; then
    for spec in "${MERIDIAN_VERDICT_TIERS[@]}"; do
      tier="${spec%%|*}"
      meridian_no_verdict_block "$tier" "reporting was opted out (MERIDIAN_REPORTING_OFF), so nothing shipped and there is no launch to read a verdict from."
    done
    return 2
  fi
  if ! command -v python3 >/dev/null 2>&1; then
    for spec in "${MERIDIAN_VERDICT_TIERS[@]}"; do
      meridian_no_verdict_block "${spec%%|*}" "python3 is not on PATH, so meridian could not be read back."
    done
    return 2
  fi
  MERIDIAN_MODE=verdict \
  MERIDIAN_VERDICT_SHA="${SHA:-$(git rev-parse HEAD)}" \
  MERIDIAN_VERDICT_DIRTY="$(git status --porcelain 2>/dev/null | wc -l)" \
  MERIDIAN_VERDICT_SPECS="$(printf '%s\n' "${MERIDIAN_VERDICT_TIERS[@]}")" \
  python3 -I -u -c "$MERIDIAN_PY"
}

# The reader. One embedded program, two modes (MERIDIAN_MODE=progress|verdict).
# Python rather than curl+jq: it parses two response shapes, joins on a timestamp,
# polls against a deadline and makes a three-way decision, and each of those is a
# place a shell pipeline fails silently into a confident wrong answer. The key is
# read from the environment and never appears in argv.
MERIDIAN_PY=$(cat <<'PY'
import json, os, re, sys, time, traceback, urllib.error, urllib.parse, urllib.request
from datetime import datetime, timezone

RP_BASE = os.environ["MERIDIAN_RP_BASE_URL"].rstrip("/")
KEY = os.environ["MERIDIAN_API_KEY"]
UA = "mise-test/1.0 (+scripts/lib/meridian-reporting.sh)"
PROJECT = os.environ.get("RP_SERVER_PROJECT") or os.environ.get("MERIDIAN_PROJECT") or "mise"
MODE = os.environ.get("MERIDIAN_MODE") or "verdict"
HTTP_TIMEOUT = int(os.environ.get("MERIDIAN_VERDICT_HTTP_TIMEOUT") or (10 if MODE == "progress" else 30))

# Per-tier bound, extended while the projection is still advancing (Forge #523:
# ten minutes of projection lag is normal for a big tier under load).
BOUND = int(os.environ.get("MERIDIAN_VERDICT_TIMEOUT") or 900)
POLL = int(os.environ.get("MERIDIAN_VERDICT_POLL") or 5)
STALL = int(os.environ.get("MERIDIAN_VERDICT_STALL") or 120)
HARD_CAP = int(os.environ.get("MERIDIAN_VERDICT_HARD_CAP") or 2 * BOUND)
HEARTBEAT = int(os.environ.get("MERIDIAN_VERDICT_HEARTBEAT") or 30)
# A tier whose flush was killed cannot be PASS, so there is little to wait for.
KILLED_BOUND = int(os.environ.get("MERIDIAN_VERDICT_KILLED_TIMEOUT") or 120)
# How long a non-retryable not_found on a listed execution is tolerated before the
# poll ends (covers any brief gap between listing and evidence becoming readable).
NOT_VISIBLE_GRACE = int(os.environ.get("MERIDIAN_VERDICT_NOT_VISIBLE_GRACE") or 60)


def _mcp_url():
    if os.environ.get("MERIDIAN_MCP_URL"):
        return os.environ["MERIDIAN_MCP_URL"]
    p = urllib.parse.urlsplit(RP_BASE)
    return urllib.parse.urlunsplit((p.scheme, p.netloc, "/mcp", "", ""))
MCP_URL = _mcp_url()


class Unreachable(Exception):
    pass


class AuthRejected(Exception):
    """401/403: never resolves by waiting, so it fails fast (Forge #906)."""


class EdgeRejected(AuthRejected):
    """A Cloudflare 'error code: 10NN' 403 that never reached Meridian (#947)."""


class NotVisible(Unreachable):
    """An MCP tool answered code=not_found, retryable=false. For an execution that
    query_executions just listed, that means this key cannot see it (typically: the
    run is unattributed because no Meridian Project matched, or the key is not granted
    that Project). Waiting does not fix it, so after a short grace it ends the poll."""


_EDGE_BAN_RE = re.compile(r"\s*error code: 1\d{3}\s*$")
_BEARER_RE = re.compile(r'Bearer(?:[ \t]|%20|\+)+[^\s"\'<>]+')


def scrub(text):
    """Redact our key and any 'Bearer <token>' span before an error body is printed."""
    if not text:
        return text
    if KEY:
        text = text.replace(KEY, "[REDACTED]")
    return _BEARER_RE.sub("Bearer [REDACTED]", text)


def fetch(url, data=None, headers=None):
    req = urllib.request.Request(url, data=data, method="POST" if data else "GET")
    req.add_header("User-Agent", UA)
    req.add_header("Authorization", "Bearer " + KEY)
    for k, v in (headers or {}).items():
        req.add_header(k, v)
    try:
        with urllib.request.urlopen(req, timeout=HTTP_TIMEOUT) as r:
            return r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        try:
            body = scrub(e.read().decode("utf-8", "replace")[:500])
        except Exception:
            body = ""
        detail = "HTTP %s from %s%s" % (e.code, urllib.parse.urlsplit(url).path,
                                         (": %s" % body) if body else "")
        if e.code == 403 and _EDGE_BAN_RE.match(body):
            raise EdgeRejected(detail)
        if e.code in (401, 403):
            raise AuthRejected(detail)
        raise Unreachable(detail)
    except Exception as e:
        raise Unreachable(scrub("%s: %s" % (type(e).__name__, e)))


def mcp(tool, args):
    """One JSON-RPC tools/call over streamable HTTP (one SSE frame, or plain JSON)."""
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/call",
                       "params": {"name": tool, "arguments": args}}).encode()
    raw = fetch(MCP_URL, body, {"Content-Type": "application/json",
                                "Accept": "application/json, text/event-stream",
                                "X-Meridian-Agent-Id": "mise-test-wrapper"})
    payload = None
    for line in raw.splitlines():
        if line.startswith("data: "):
            payload = line[6:]
    env = json.loads(payload if payload is not None else raw)
    if "error" in env:
        raise Unreachable("%s: %s" % (tool, env["error"].get("message", "rpc error")))
    result = env.get("result") or {}
    text = (result.get("content") or [{}])[0].get("text", "")
    if result.get("isError"):
        sc = result.get("structuredContent") or {}
        if sc.get("code") == "not_found" and sc.get("retryable") is False:
            raise NotVisible("%s: %s" % (tool, scrub(text[:200])))
        raise Unreachable("%s: %s" % (tool, scrub(text[:200])))
    return json.loads(text)


def txt(v):
    """Meridian wraps free text as {"untrusted": ..., "provenance": ...}. Data, not
    instructions; unwrapped only to compare it."""
    if isinstance(v, dict) and "untrusted" in v:
        return v.get("untrusted")
    return v


def iso_epoch(s):
    """RP sends '…+00:00', the execution surface '…Z'. A string with neither is
    REFUSED rather than guessed as UTC (#855)."""
    if s is None:
        return None
    s = str(s).strip()
    if s.endswith("Z"):
        s = s[:-1] + "+00:00"
    d = datetime.fromisoformat(s)
    if d.tzinfo is None:
        raise ValueError("timestamp %r carries no UTC offset; refusing to guess its zone" % (s,))
    return d.timestamp()


def attrs_of(launch):
    return {txt(a.get("key")): txt(a.get("value")) for a in (launch.get("attributes") or [])}


# The RP list surface's name/attribute filters FAIL OPEN (an unfiltered page comes
# back with a plausible total; meridian#1596), so selection happens HERE, client-side.
# Paging keys are snake_case. EARLIEST launch at or after this tier started with the
# right name and sut-sha, never "newest": a later concurrent run on the same sha
# would otherwise be handed to this tier silently.
def find_launch(tier, after_epoch, sha):
    url = "%s/%s/launch?page.size=100" % (RP_BASE, urllib.parse.quote(PROJECT))
    doc = json.loads(fetch(url))
    want = "mise-" + tier
    best = None
    for c in doc.get("content") or []:
        if txt(c.get("name")) != want:
            continue
        if attrs_of(c).get("meridian.git.sut-sha") != sha:
            continue
        st = iso_epoch(c.get("start_time"))
        if st is None or st < after_epoch - 5:
            continue
        if best is None or st < iso_epoch(best.get("start_time")):
            best = c
    return best


def launch_finished(launch):
    """Has the logger finished the launch (flushed)? IN_PROGRESS means it has not.
    An absent status is not read as 'still running'; the projection state decides."""
    status = (txt(launch.get("status")) or "").upper()
    return status != "IN_PROGRESS"


# No endpoint maps an RP launch to its TestExecution. The projection copies the
# launch's start instant verbatim, so that (plus suite name) is the join.
def find_execution(suite, launch_start):
    frm = datetime.fromtimestamp(launch_start - 120, timezone.utc).isoformat()
    til = datetime.fromtimestamp(launch_start + 120, timezone.utc).isoformat()
    doc = mcp("query_executions", {"sourceFormat": "reportportal",
                                   "pageSize": 100, "from": frm, "until": til})
    for row in doc.get("items") or []:
        if txt(row.get("suiteName")) != suite:
            continue
        st = iso_epoch(row.get("startedAt"))
        if st is not None and abs(st - launch_start) <= 1.0:
            return row
    return None


# caveats[] is a CLOSED code set (get_execution_evidence). BLOCKING codes mean "this
# number may be wrong": the tier prints NO VERDICT with the code named. QUALIFYING
# codes are printed beside a real number.
BLOCKING = {
    "ZERO_EVIDENCE": "meridian recounted and nothing actually executed",
    "PROJECTION_INCOMPLETE": "the projection has not finished; this count is partial",
    "PROJECTION_UNTRACKED": "meridian is not tracking this projection at all",
    "COUNTERS_DIVERGED": "stored and recounted totals disagree; neither is trustworthy",
    "COMPLETED_WITH_FAULTS": "the projection completed with faults",
    "SHADOW_LEAVES_OUTSTANDING": "results reached meridian but are not materialised yet; the count is partial",
    "SUT_SHA_MISSING": "no commit correlation; the verdict names no SHA",
    "RESULTS_SHORTFALL": "the run declared more selected tests than reached meridian; re-run",
    "NO_TESTS_SELECTED": "the run selected zero tests; that is not a pass (check the filter)",
}
QUALIFYING = {
    "SUT_SHA_ROLE_UNSPECIFIED": "the SHA's correlation role was never asserted",
    "SUBSET_RUN_UNVERIFIED": "meridian could not verify the subset selection",
    "PARTIAL_LABEL_PRESENT": "the run is labelled partial",
    "AGENT_STATUS_CONTRADICTED": "the agent's reported status contradicted the recount",
    "PLATFORM_FAULT": "meridian itself failed while handling this run; see fault lines",
    "RETENTION_PURGED": "individual results were purged by retention; stored counters are the only record",
    "COUNTERS_DIVERGED_SURPLUS": "stored and recounted totals disagree, but the recount is a SURPLUS, "
                                 "nothing is outstanding and neither reading holds a failure (Forge #448)",
}


def failed_of(c):
    c = c or {}
    return (c.get("failed") or 0) + (c.get("errored") or 0)


def declared_selected(attrs):
    try:
        v = int(str(attrs.get("meridian.run.selected-count")).strip())
    except (TypeError, ValueError):
        return None
    return v if v > 0 else None


def new_out(tier, state, note):
    return {"tier": tier, "launch": "-", "execution": "-", "sutsha": "-", "counts": None,
            "counts_stored": None, "caveats": [], "faults": [], "reason": None,
            "state": "-", "reconciled": None, "declared": None, "result": "NO VERDICT",
            "run_state": state, "note": note}


def resolve(tier, suite, tier_start, state, note, sha):
    out = new_out(tier, state, note)
    if state in ("build-failed", "not-run"):
        out["reason"] = ("%s — no test ran, nothing was shipped, so meridian holds nothing "
                         "to read." % (note or state))
        return out

    bound = KILLED_BOUND if state == "flush-killed" else BOUND
    hard_cap = bound if state == "flush-killed" else max(bound, HARD_CAP)
    started = time.time()
    deadline = started + bound
    last_heartbeat = started
    progress_sig, last_progress = None, started
    launch, row, ev, last = None, None, None, None
    not_visible_since = None
    while True:
        try:
            # Re-read the launch every poll: its status is how a finished flush shows.
            found = find_launch(tier, tier_start, sha)
            if found is not None:
                launch = found
                out["launch"] = str(launch.get("id"))
                attrs = attrs_of(launch)
                out["sutsha"] = attrs.get("meridian.git.sut-sha") or "-"
                out["declared"] = declared_selected(attrs)
            if launch is None:
                last = ("no mise-%s launch for %s has appeared in project %r at %s"
                        % (tier, sha[:7], PROJECT, RP_BASE))
            else:
                if row is None:
                    row = find_execution(suite, iso_epoch(launch.get("start_time")))
                if row is None:
                    last = ("launch %s is there, but no TestExecution projected from it is "
                            "visible to this key yet" % out["launch"])
                else:
                    out["execution"] = row.get("id") or "-"
                    try:
                        ev = mcp("get_execution_evidence", {"executionId": row["id"]})
                        not_visible_since = None
                    except NotVisible as e:
                        not_visible_since = not_visible_since or time.time()
                        if time.time() - not_visible_since < NOT_VISIBLE_GRACE:
                            raise
                        out["state"] = row.get("projectionState") or "-"
                        out["reason"] = (
                            "meridian lists execution %s for this launch (projectName: %s, "
                            "environment: %s), but get_execution_evidence answers not_found "
                            "(non-retryable) to this API key, so the evidence that makes a count "
                            "trustworthy cannot be read. Typically the run is UNATTRIBUTED: no "
                            "Meridian Project named %r exists, or this key is not granted it. "
                            "Create the Project / grant the key, then re-run the tier. (%s)"
                            % (out["execution"], txt(row.get("projectName")) or "none",
                               txt(row.get("environmentName")) or "?", PROJECT, e))
                        return out
                    counters = ev.get("counters") or {}
                    out["state"] = ev.get("projectionState") or row.get("projectionState") or "-"
                    out["reconciled"] = counters.get("reconciled")
                    status = txt(ev.get("status")) or txt(row.get("status"))
                    if status == "Aborted":
                        out["counts"] = counters.get("recounted") or counters.get("stored") or {}
                        out["incomplete"] = True
                        out["reason"] = ("meridian marked this execution Aborted: the ingest ended "
                                         "without completing. TERMINAL; no later read produces a "
                                         "verdict. Re-run the tier.")
                        return out
                    finished = launch_finished(launch)
                    if not finished:
                        last = "launch %s is still IN_PROGRESS (the logger has not finished flushing)" % out["launch"]
                    elif out["state"] == "Complete" and counters.get("reconciled") is True:
                        break
                    elif (out["state"] == "Complete" and "COUNTERS_DIVERGED" in (ev.get("caveats") or [])
                          and (ev.get("rpShadow") or {}).get("outstandingLeaves") == 0):
                        break   # a settled divergence: a fixed point, not a pending state
                    else:
                        last = "projectionState=%s, reconciled=%s" % (out["state"], counters.get("reconciled"))
        except EdgeRejected as e:
            out["reason"] = ("an edge proxy refused this request before it reached meridian (%s). "
                             "A Cloudflare 'error code: 1010' bans the User-Agent; it is not a "
                             "credential failure." % e)
            return out
        except AuthRejected as e:
            out["reason"] = ("meridian rejected the credential (%s). Waiting would not help; fix "
                             "MERIDIAN_API_KEY." % e)
            return out
        except Unreachable as e:
            last = "meridian unreachable: %s" % e

        rp = (ev or {}).get("rpShadow") or {}
        sig = (out["launch"], out["execution"], out["state"], out["reconciled"],
               txt((launch or {}).get("status")), rp.get("expectedLeaves"), rp.get("outstandingLeaves"))
        if sig != progress_sig:
            progress_sig, last_progress = sig, time.time()

        now = time.time()
        if now >= deadline:
            if now < started + hard_cap and (now - last_progress) < STALL:
                deadline = min(started + hard_cap, now + STALL)
            else:
                prog = ("still advancing when the %ds hard cap expired" % hard_cap
                        if (now - last_progress) < STALL
                        else "no observed progress for %ds" % round(now - last_progress))
                hint = ""
                if launch is None or row is None:
                    hint = (" If this persists, check that a Meridian Project named %r exists, "
                            "that this API key is granted access to it, and that the launch "
                            "carried meridian.environment." % PROJECT)
                out["reason"] = ("gave up waiting after %ds: %s; %s.%s"
                                 % (round(now - started), last or "no signal", prog, hint))
                return out
        if now - last_heartbeat >= HEARTBEAT:
            last_heartbeat = now
            print("... tier %r still waiting on meridian (%ds): %s"
                  % (tier, round(now - started), last or "no signal yet"), file=sys.stderr)
        time.sleep(min(POLL, max(0.1, deadline - time.time())))

    # Settled. Everything below reads meridian's numbers, never a local one.
    counters = ev.get("counters") or {}
    stored = counters.get("stored") or {}
    rec = counters.get("recounted") or stored or {}
    out["counts"] = rec
    out["counts_stored"] = stored if (stored and stored != rec) else None
    out["sutsha"] = ((ev.get("sutSha") or {}).get("sha")) or out["sutsha"]
    out["caveats"] = list(ev.get("caveats") or [])
    out["faults"] = list(ev.get("faults") or [])
    saw_failure = failed_of(rec) or failed_of(stored)

    # The one narrow downgrade kept from Forge: a divergence that is a pure SURPLUS,
    # with nothing outstanding and no failure on either reading, cannot hide a result.
    if ("COUNTERS_DIVERGED" in out["caveats"] and not saw_failure
            and (rec.get("total") or 0) >= (stored.get("total") or 0)
            and (ev.get("rpShadow") or {}).get("outstandingLeaves") == 0):
        out["caveats"] = [c for c in out["caveats"] if c != "COUNTERS_DIVERGED"]
        out["caveats"].append("COUNTERS_DIVERGED_SURPLUS")

    blocked = [c for c in out["caveats"] if c in BLOCKING]
    if blocked:
        out["reason"] = "; ".join("%s (%s)" % (c, BLOCKING[c]) for c in blocked)
        # A seen failure outranks a blocking caveat: FAIL is the safe direction.
        # Except where the failure count itself is in doubt, or cannot be quoted by sha.
        if saw_failure and not ({"ZERO_EVIDENCE", "SUT_SHA_MISSING", "NO_TESTS_SELECTED"} & set(blocked)):
            out["result"] = "FAIL"
            out["reason"] += ("; reported FAIL anyway: %d case(s) failed on meridian's own counts"
                              % saw_failure)
        return out

    # The sha meridian STORED must be the sha under test, or the verdict is about
    # some other commit.
    if out["sutsha"] != sha:
        out["reason"] = ("meridian holds sut-sha %s for this launch, but the commit under test "
                         "is %s" % (out["sutsha"], sha))
        return out

    # Truncation, judged on meridian-side numbers only: the count the runner DECLARED
    # at launch start (read back from meridian's stored attributes) against what
    # meridian's arrival census and counters hold. Meridian also raises
    # RESULTS_SHORTFALL for this; checked here too so an older deployment cannot
    # wave a short launch through.
    declared = out["declared"]
    arrived = (ev.get("rpShadow") or {}).get("expectedLeaves")
    holds = rec.get("total") or 0
    if declared is not None and ((arrived is not None and arrived < declared) or holds < declared):
        out["reason"] = ("TRUNCATED: the run declared %d selected, meridian's arrival census holds "
                         "%s and its counters hold %d. Missing outcomes could be the failure."
                         % (declared, "?" if arrived is None else arrived, holds))
        if saw_failure:
            out["result"] = "FAIL"
        return out

    if saw_failure:
        out["result"] = "FAIL"
    elif state == "flush-killed":
        out["reason"] = ("meridian's counts are clean, but the test host's flush was killed by the "
                         "watchdog, so shipping is unverified. Re-run the tier.")
    else:
        out["result"] = "PASS"
    return out


def render(out):
    print()
    print("===== VERDICT (from Meridian) =====")
    print("tier: %s" % out["tier"])
    print("launch: %s" % out["launch"])
    if out["execution"] != "-":
        print("execution: %s" % out["execution"])
    print("meridian.git.sut-sha: %s" % out["sutsha"])
    c = out["counts"]
    if out.get("incomplete"):
        print("arrived: %d (an arrival census of an INCOMPLETE ingest, NOT a result)"
              % ((c or {}).get("total") or 0))
    elif c:
        print("results: %d total · %d passed · %d failed"
              % (c.get("total") or 0, c.get("passed") or 0, failed_of(c)))
    else:
        print("results: none (meridian has no settled counts for this launch)")
    st = out["counts_stored"]
    if st:
        print("  (recounted above; meridian's STORED counters read %d total · %d passed · %d failed)"
              % (st.get("total") or 0, st.get("passed") or 0, failed_of(st)))
    if out["run_state"] not in ("build-failed", "not-run"):
        print("projection: %s, reconciled: %s" % (
            out["state"], {True: "yes", False: "no"}.get(out["reconciled"], "unknown")))
        print("declared selected: %s" % ("none" if out["declared"] is None else out["declared"]))
    for code in out["caveats"]:
        if code in BLOCKING:
            print("caveat: %s — %s [BLOCKING]" % (code, BLOCKING[code]))
        elif code in QUALIFYING:
            print("caveat: %s — %s" % (code, QUALIFYING[code]))
        else:
            print("caveat: %s — not in the known caveat set; treated as advisory" % code)
    for f in out["faults"]:
        print("fault: [%s] %s%s — %s%s" % (
            f.get("scope") or "?", txt(f.get("source")) or "?",
            (" (%s)" % f["exceptionType"]) if f.get("exceptionType") else "",
            scrub(str(txt(f.get("message")) or "(no message)")),
            "  [after the last result]" if f.get("afterLastResult") is True else ""))
    if out["reason"]:
        print("reason: %s" % out["reason"])
    print("RESULT: %s" % out["result"])
    print("===================================")


def main_verdict():
    sha = os.environ["MERIDIAN_VERDICT_SHA"]
    specs = [s for s in (os.environ.get("MERIDIAN_VERDICT_SPECS") or "").splitlines() if s.strip()]
    if int(os.environ.get("MERIDIAN_VERDICT_DIRTY") or 0):
        print()
        print("WARNING: the working tree has %s modified/untracked paths; sut-sha names HEAD, "
              "not exactly what ran." % os.environ.get("MERIDIAN_VERDICT_DIRTY"))
    worst = 0
    for spec in specs:
        tier, suite, start, state, note = (spec.split("|", 4) + [""] * 5)[:5]
        # A crash here must never read as a verdict (#932): exit 1 is Python's code
        # for an uncaught exception AND this program's code for FAIL.
        try:
            out = resolve(tier, suite, float(start or 0), state, note, sha)
            render(out)
            if out["result"] == "FAIL":
                worst = max(worst, 1)
            elif out["result"] != "PASS":
                worst = max(worst, 2)
        except Exception as e:
            print()
            print("===== VERDICT (from Meridian) =====")
            print("tier: %s" % tier)
            print("launch: -")
            print("meridian.git.sut-sha: -")
            print("results: none (internal harness error)")
            print("reason: this reader raised %s: %s. An INTERNAL HARNESS ERROR, not meridian's "
                  "verdict." % (type(e).__name__, scrub(str(e))))
            print("RESULT: NO VERDICT")
            print("===================================")
            traceback.print_exc(file=sys.stderr)
            worst = max(worst, 2)
    return worst


def main_progress():
    """One line for the flush watchdog: 'launch=<id> items=<n>', 'no-launch-yet', or
    'unreachable: …' (no information, never read as a stall or as progress)."""
    try:
        lid = os.environ.get("MERIDIAN_LAUNCH_ID") or None
        if lid is None:
            sha = os.environ.get("SHA") or ""
            launch = find_launch(os.environ["MERIDIAN_TIER"], float(os.environ["MERIDIAN_AFTER"]), sha)
            if launch is None:
                print("no-launch-yet")
                return 0
            lid = launch.get("id")
        # item?filter.eq.launchId is the one RP filter measured to actually filter.
        doc = json.loads(fetch("%s/%s/item?filter.eq.launchId=%s&page.size=1"
                               % (RP_BASE, urllib.parse.quote(PROJECT), lid)))
        total = (doc.get("page") or {}).get("total_elements")
        print("launch=%s items=%s" % (lid, "unknown" if total is None else total))
    except Exception as e:
        print("unreachable: %s: %s" % (type(e).__name__, scrub(str(e))[:160]))
    return 0


if __name__ == "__main__":
    sys.exit(main_progress() if MODE == "progress" else main_verdict())
PY
)
