#!/usr/bin/env bash
# scripts/test.sh <unit|integration|e2e|all> — THE sanctioned way to run a Mise test tier.
#
# It streams the run into Meridian (ReportPortal v5 API) and then READS THE VERDICT
# BACK FROM MERIDIAN, printing one block per tier:
#
#   ===== VERDICT (from Meridian) =====
#   tier: unit
#   launch: <launch id>
#   meridian.git.sut-sha: <sha meridian stored>
#   results: N total · N passed · N failed
#   ...
#   RESULT: PASS | FAIL | NO VERDICT
#   ===================================
#
# That block is the only answer to "did the tests pass". The .trx this script writes
# is moved to .ci-trx/raw/<tier>.trx.notaverdict once the run ends, and neither it,
# the console output nor dotnet's exit code is ever read to decide the result. If
# Meridian cannot be reached, or the launch cannot be found or has not settled, the
# result is NO VERDICT. There is no fallback to a local reading.
#
# A .trx still sitting at .ci-trx/<tier>.trx after a run means the run was cut short
# (the flush watchdog killed it, or the script was interrupted): that run streamed
# incompletely and is unverified.
#
# Exit: 0 only when Meridian says PASS for every tier run. 1 = some tier FAIL.
#       2 = some tier NO VERDICT (including MERIDIAN_REPORTING_OFF=1). 64 = usage.
#
# Credentials: ~/.config/mise/meridian.env, else ~/.config/forge/meridian.env (or
# $MISE_MERIDIAN_ENV). Only MERIDIAN_RP_BASE_URL / MERIDIAN_API_KEY / MERIDIAN_RP_LAN_URL
# are taken from the file. Target: MERIDIAN_PROJECT (default mise), MERIDIAN_ENVIRONMENT
# (default Mise-Local, Mise-CI when CI is set), from your environment only.
# See scripts/lib/meridian-reporting.sh for every knob and the reason for each guard.
set -uo pipefail

usage() {
  printf 'usage: %s <unit|integration|e2e|all>\n' "$(basename "$0")" >&2
  exit 64
}
[ $# -eq 1 ] || usage

case "$1" in
  unit|integration|e2e) TIERS=("$1") ;;
  all) TIERS=(unit integration e2e) ;;
  *) usage ;;
esac

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT" || exit 2

# shellcheck source=scripts/lib/meridian-reporting.sh
source "$ROOT/scripts/lib/meridian-reporting.sh"

RESULTS_DIR="$ROOT/.ci-trx"
RAW_DIR="$RESULTS_DIR/raw"

tier_project() {
  case "$1" in
    unit)        echo "tests/Mise.UnitTests" ;;
    integration) echo "tests/Mise.IntegrationTests" ;;
    e2e)         echo "tests/Mise.EndToEndTests" ;;
  esac
}

SHA="$(git rev-parse HEAD)" || { echo "not a git checkout" >&2; exit 2; }
SHORT="$(git rev-parse --short HEAD)"
export SHA SHORT

if [ -n "$(git status --porcelain 2>/dev/null)" ]; then
  printf '\033[33m! the working tree is dirty\033[0m — this run tests uncommitted content, but meridian\n'
  printf '  will record it as %s. Commit first if the verdict is meant to stand for that sha.\n' "$SHORT"
fi

if ! meridian_load_env || ! configure_meridian; then
  # Nothing ran and nothing shipped: there is no launch, so the honest answer is
  # NO VERDICT, printed in the same shape as every other answer.
  meridian_no_verdict_block "$1" "meridian reporting could not be configured (see the message above); no tier ran."
  exit 2
fi

run_tier() {
  local tier="$1" project csproj suite selected="" start rc trx
  project="$(tier_project "$tier")"
  suite="$(basename "$project")"
  trx="$RESULTS_DIR/${tier}.trx"

  printf '\n\033[1m── tier %s (%s) ──\033[0m\n' "$tier" "$project"

  csproj="$(find "$project" -maxdepth 1 -name '*.csproj' 2>/dev/null | head -n 1)"
  if [ -z "$csproj" ]; then
    printf '\033[31m✗ no .csproj in %s\033[0m — tier not run.\n' "$project"
    meridian_verdict_track "$tier" "$suite" "$(date +%s)" not-run "no test project at $project"
    return
  fi

  # THE BUILD GATE (Forge #564): a tree that did not compile has no binaries of its
  # own, so a test run now would execute leftovers from an earlier build and ship them
  # under this sha. No build, no run, nothing shipped.
  if ! dotnet build "$csproj" --nologo -v q; then
    printf '\033[31m✗ build failed\033[0m — tier %s not run, nothing shipped.\n' "$tier"
    meridian_verdict_track "$tier" "$suite" "$(date +%s)" build-failed "the build failed"
    return
  fi

  if [ ${#RP_LOGGER[@]} -gt 0 ]; then
    selected="$(meridian_selected_count "$csproj")"
    printf '\033[36m● meridian: mise-%s declares %s selected\033[0m\n' \
      "$tier" "${selected:-NO count (discovery could not vouch for one)}"
  fi

  rm -f "$trx" "$RAW_DIR/${tier}.trx.notaverdict"
  start="$(date +%s)"

  RP_LAUNCH_NAME="mise-$tier" \
  RP_LAUNCH_ATTRIBUTES="$(meridian_launch_attributes "$suite" "$selected")" \
  meridian_run_bounded "$trx" "$tier" "$start" \
    dotnet test "$csproj" --no-build --nologo -v q \
      --logger "trx;LogFileName=${tier}.trx" \
      "${RP_LOGGER[@]+"${RP_LOGGER[@]}"}" \
      --results-directory "$RESULTS_DIR"
  rc=$?

  # The exit code is recorded for the harness only. It says a run happened, never
  # what its verdict is.
  printf '\033[2m(dotnet test exited %d: whether a run happened, not its verdict)\033[0m\n' "$rc"

  if [ "$rc" -eq 97 ]; then
    # Left in place deliberately: a .trx at .ci-trx/<tier>.trx marks an incomplete stream.
    meridian_verdict_track "$tier" "$suite" "$start" flush-killed "the post-test flush was killed"
    return
  fi
  if [ -f "$trx" ]; then
    mkdir -p "$RAW_DIR"
    mv -f "$trx" "$RAW_DIR/${tier}.trx.notaverdict"
  fi
  meridian_verdict_track "$tier" "$suite" "$start" ran ""
}

for tier in "${TIERS[@]}"; do
  run_tier "$tier"
done

printf '\n\033[1m── reading the verdict back from meridian ──\033[0m\n'
meridian_verdicts
verdict_rc=$?

case "$verdict_rc" in
  0) printf '\n\033[32mMeridian: PASS\033[0m for %s at %s\n' "${TIERS[*]}" "$SHORT"; exit 0 ;;
  1) printf '\n\033[31mMeridian: FAIL\033[0m (see the VERDICT blocks above)\n'; exit 1 ;;
  *) printf '\n\033[33mNO VERDICT\033[0m: at least one tier has no settled answer from meridian; unverified.\n'; exit 2 ;;
esac
