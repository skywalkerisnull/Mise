# Phase 3: People, who's home and allergy warnings Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Know who eats here: people with portions, allergies and dislikes, linked to their sign-in automatically; who's out for a meal; who's eating each meal (several meals per slot), with servings, the shopping list and freezer portions worked out from that on read; and allergy and dislike warnings (never blocking) on recipes, the add sheet and the plan.

**Architecture:** API first. A new package `mise.household.v1` holds `PeopleService` (people, sign-in claiming, unlink/link/merge, absences, food warnings) in `proto/mise/household/v1/people.proto`, with `FoodWarning` in its own import-free `food_warning.proto` so that `plans.proto` can use it without an import cycle (`people.proto` imports `plans.proto` for `MealSlot`). `MealEntry` gains `eater_ids = 18` plus output fields `26`–`30`, and `MealPlanService` gains `SetMealEntryEaters`. The rules live in small pure classes (`PeopleRules`, `PersonClaims`, `WhoIsEating`, `FreezerPortions`, `FoodWarnings`) unit-tested without a database; one scoped DB service, `MealServings`, resolves servings for any set of entries and re-adjusts freezer portions, and is shared by both gRPC services. The web side stays static SSR + htmx: People screens mirror the takeaway screens (page + `/_`-prefixed panel fragment, `OverlayKind.Panel`), and every new action is a form post that redirects, or under htmx returns the fragment.

**Tech Stack:** .NET 11, gRPC + JSON transcoding, EF Core + PostgreSQL 17, Blazor static SSR + htmx 2, xUnit v3, `HtmlRenderer` + AngleSharp (component tests), Testcontainers, Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-18-fridge-door-redesign-design.md`: sections "People (who's eating)", "Who's home (absences)" and, overriding them where they differ, "Decisions from the builder check". Design references: `src/Mise.Server/wwwroot/css/mise.css` (canonical since phase 1), `docs/design/SCREENS-SPEC.md` (sample household: Mum, Dad, Ella 9 ¾ allergic to peanuts, Sam 6 ½ dislikes mushrooms; 3¼ portions → serves 4), and the renders `m-people`, `m-person-edit`, `d-people`, `m-mark-out`, `m-day-whos-home`, `d-plan-whos-home`, `m-recipe-allergy`, `m-add-cook`, `d-add`, `m-day`. Phase 2's plan (`docs/superpowers/plans/2026-12-18-phase2-plan-redesign.md`) lists the plan components, routes and helpers this phase builds on (`PlanLoader`, `PlanView.Build`, `DayPanelModel`, `AddMealModel`, `PlanActionAsync`, `IsHtmx`, `PlanBodyAsync`, `panel.js`, `OverlayKind.Panel`, `PlanUi`).

## Global Constraints

- Static SSR + htmx only: never `@rendermode`, no SignalR circuit, no WebAssembly (ADR-0002). **Every action also works as a plain form post with JavaScript off**; htmx re-renders are enhancements.
- Proto first: write and review the proto change before the handler. Every RPC has a `google.api.http` annotation; every field and method has a description comment (ARCH-006). Changes are additive. `buf lint` (STANDARD) and `buf breaking` stay clean (this repo is SHA-256: run `buf breaking` against a `git archive main buf.yaml proto` export, as phase 2 did). No hand-written API controllers.
- Field numbers: `MealEntry` uses `18` (`eater_ids`, as the spec names it) and `26`–`30` (below). **Leave `31` and up free** for phases 4–5 (cook sessions). `Person` uses `1`–`12`.
- Persistence: EF Core native tables (no JSONB; `text[]` is fine for the food lists, as `recipes.tags` does). Each migration comes from `dotnet ef migrations add <Name> --project src/Mise.Server --output-dir Data/Migrations` (`dotnet tool restore` first), forward-only, never edited once applied (ARCH-020–022). Back-fill with `migrationBuilder.Sql` inside the new migration.
- Auth: deny by default. `PeopleService` is `[Authorize(Policy = MisePolicies.Member)]`; person create/update/delete/unlink/link/merge and `SetMealEntryEaters` are `[Authorize(Policy = MisePolicies.Parent)]`. `SetAbsence`/`ClearAbsence` are Member, and the handler refuses a child changing anyone but their own linked person (PERMISSION_DENIED). Parent-only web endpoints carry `.RequireAuthorization(MisePolicies.Parent)`. **Permissions always come from the sign-in's claims (IDN-030), never from `Person.role`**: the person's role is descriptive and sets defaults.
- Warnings are errors: every task ends with `dotnet build Mise.slnx` at 0 warnings, 0 errors.
- Raw colours only in `wwwroot/css/mise.css` custom-property declarations (`StylesheetTests`). No inline `style` with colours or opacity; add classes instead (`.avatar--out`, `.avatar--sm`, …).
- Copy: sentence case, Australian English, buttons say what happens, no emoji. The allergy headline is exactly `Contains peanuts — Ella is allergic` (spec, em dash). A dislike is a muted note, `Sam doesn't like mushrooms`. Portions show as `½`, `¾`, `1`, `1½`.
- Desktop from `min-width: 64rem`, phone below, one markup (`.only-phone` / `.only-desktop`). Touch targets ≥ 44 px. One visible `h1` per page per layout (`LayoutSweepTests`).
- Commits on branch `fridge-door` only. Never push, never deploy, never touch `main`. Commit messages end with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01FUr7UTBr8xeXHDPKhnrrPh
  ```
- **Test verdicts** (binding on every worker, verbatim from the user's standing instructions): "On any repo that streams its test runs into Meridian (Meridian itself, Forge), there is exactly one acceptable way to answer "did the tests pass": 1. Run the tier through the sanctioned wrapper so the results stream into Meridian. 2. Read the pass/fail back from Meridian — the ===== VERDICT (from Meridian) ===== block the wrapper prints (launch id, results: N total · N passed · N failed, RESULT:), or the launch itself via the API/MCP. 3. Report it by quoting the launch id and meridian.git.sut-sha. Reading a local file or console line to establish that verdict is prohibited. Not a .trx, not .ci-trx/raw/*.trx.notaverdict, not <Counters>, not run.json, not a coverage file, not an xUnit Passed!/Failed! line, not a dotnet exit code, not a task notification's exit code. If there is no verdict, the answer is "no verdict." This binds every worker you spawn. A worker that cannot run tiers reports "builds clean, tiers not run, no Meridian verdict" — never a bare N/N passed."
  Use `dotnet test --filter …` for red/green while working, never as the result. Each task's last step runs the affected tiers through `scripts/test.sh <tier>` and records the VERDICT block (launch id, `meridian.git.sut-sha`) under "Notes (Task N, as built)" at the end of the task, with anything built differently from the plan. Missing block or `RESULT: NO VERDICT` → record "no verdict" (every phase 1 and 2 run ended that way: there is no `mise` Meridian project for the key).

## Calls made without the user (asleep; noted for review)

1. **Claiming happens in the API, triggered at sign-in.** `ClaimMyPerson` (`POST /v1/people:claim`) is idempotent: a linked subject gets its person; an unlinked one claims the oldest unlinked, still-claimable person whose first name matches (case-insensitive); otherwise a person is created. The web calls it from the OIDC `OnTokenValidated` event with the fresh access token (failures are logged, never block sign-in). The API also claims lazily wherever it needs "me" (voting, a child's own absence), so bearer-only clients such as the Coles extension link too. GETs never claim.
2. **First name** = the `given_name` claim, else the first whitespace-separated word of `name`, else `preferred_username`. A created person is named that first name (de-duplicated as "Sam 2"), so the list reads "Mum, Dad, Ella" once parents rename. Role comes from the `mise_role` claim (parent wins); default portion is 1 for a parent and ¾ for a child; colour is the least-used of p1–p5.
3. **Unlink stops name matching for that person.** An unlinked person is not claimed by name again (`claimable_by_name = false`), otherwise the same sign-in would re-claim it at once. A parent re-links with **Link** (moves a sign-in from another person onto this one) or folds a duplicate in with **Merge**. This is also the mock → Entra ID path.
4. **Merge** keeps the target and removes the other: the sign-in moves if the target has none (both signed in → FAILED_PRECONDITION "Both have a sign-in. Unlink one first."), allergies and dislikes are unioned, and eaters, absences and votes are re-pointed. You cannot remove or merge away your own person.
5. **Age** is an optional display field (renders show "Child, 9"); the spec does not name it, and it drives nothing.
6. **Empty `eater_ids` means "everyone home who isn't named on another planned meal in that slot" for the first planned entry in the slot's order with an empty list only**; a later planned entry with an empty list gets nobody (servings 0 unless `servings_override`), so two meals never both buy for everyone. This is the spec's "defaults onto the first". *(Revised after the final review: the first build gave every empty entry everyone home, so two meals with nobody named were both bought in full.)* The slot's order is `meal_entries.placed_at` (`place_time` on the contract): set when an entry is added, chosen or moved, so a meal dropped onto an occupied board cell, or moved there with "Move to…", joins the end of the stack and gets nobody rather than taking the default from the meal already there. A candidate with an empty list gets the rest only while no planned entry in the slot has taken them (as it would once chosen, when it joins the end). Stacked meals nobody is eating show "No one yet" (tiles, Tonight, board, day sheet), with "Who's eating?" on the board card and "Choose who's eating" on the day sheet opening the eaters panel. Freezer portions follow: a later freezer meal with nobody named takes nothing, and takes its portions once it becomes the first (the earlier meal removed, skipped or moved away). Explicit eaters who are out are dropped on read.
7. **Servings.** `servings` on create or `SetMealEntryEaters`, when above 0, is stored as `servings_override` and wins; 0 means "work it out": `ceil(Σ portions of who's eating)`. With nobody in the household yet, the old defaults apply (recipe servings; 4 for leftovers and takeaway). With people but nobody eating, servings are 0, the meal is left off the shopping list and shows "Nobody's home".
8. **Existing meals keep their servings.** The migration copies every existing entry's `servings` into `servings_override`, so lists already bought don't change. A parent clears it from the "Who's eating" panel (leave Servings blank).
9. **Freezer portions.** `portions_taken` replaces the old `servings` column for what a planned freezer meal took out of its batch. Explicit changes (create, choose, `SetMealEntryEaters`) refuse when the batch is short. Indirect changes (absences, someone else's meal joining the slot, a portion edit, a removed person) adjust today's and future uncooked, un-overridden freezer meals as far as the batch allows: fewer eaters put portions back; more take what's there, and the tile says "Freezer · 3 portions for 4".
10. **Votes.** `meal_votes.person_id` (nullable) is set on every new vote. Old votes are linked when their subject is claimed (the migration has no people to map to yet), the rest keep their stored name. One vote per sign-in per slot stays keyed by subject.
11. **Allergy matching** uses `IngredientMatch` (whole words, plurals folded) as the spec says, plus one safety widening: a **one-word allergy also matches the end of a word** ("nuts" warns on "walnuts" and "peanuts", "milk" on "buttermilk"). False positives only add a warning, which never blocks; a missed allergen is the worse failure. Dislikes stay whole-word only.
12. **Food lists are edited as comma-separated text** ("peanuts, sesame") with chips shown above, not the render's per-chip add/remove buttons: those would need several submit buttons in one form, and Enter in a text box would press the first one (a "Remove" chip) without JS.
13. **Who's home toggles** on the day sheet act on dinner (as the render shows); "Who's out…" opens the mark-out sheet for notes and other slots. A child sees every person but can only toggle themselves; the others render disabled.
14. **The recipe page's "Who's eating"** is a GET form (`?eaters=id,id`), defaulting to everyone in the household; Serves follows the ticked portions unless `servings` is given. Phase 5's cook sessions will reuse it.

## Review Focus

1. **Nobody eating** (everyone out for Friday dinner, or a household with no people yet): the meal shows "Nobody's home" and buys nothing, while an empty household falls back to the recipe's servings. Pinned in Task 3 (`WhoIsEatingTests.Nobody_home_serves_nobody`, `…An_empty_household_uses_the_fallback`, `WhoIsEatingApiTests.A_meal_nobody_is_home_for_is_left_off_the_shopping_list`).
2. **Allergies written as families or plurals** ("nuts" against "walnuts", "peanuts" against "peanut butter", "Peanuts" capitalised): they warn. Pinned in Task 5 (`FoodWarningsTests.A_one_word_allergy_also_matches_the_end_of_a_word`, `…Plurals_and_case_are_ignored`).
3. **A child posting someone else's absence** (crafted form or REST call): PERMISSION_DENIED, nothing stored, and the web shows Denied. Pinned in Task 2 (`AbsencesApiTests.A_child_cannot_mark_someone_else_out`) and Task 7 (`WhosHomeJourneyTests.A_child_can_only_mark_themselves_out`).
4. **Freezer stock running short when someone comes home** (absence cleared, more eaters than portions left): it takes what's left, never goes negative, says "3 portions for 4", and gives portions back when people go out. Pinned in Task 4 (`FreezerPortionsTests`, `FreezerEatersApiTests.Coming_home_takes_only_what_is_left`).
5. **Claiming twice or with a clashing first name** (two unlinked "Sam"s, a second sign-in called Sam, the same sign-in again): the same sign-in always gets the same person; the oldest matching person is claimed; a clash creates "Sam 2". Pinned in Task 1 (`PersonClaimsTests.The_oldest_matching_unlinked_person_is_claimed`, `PeopleApiTests.Claiming_twice_returns_the_same_person`).

---

## File structure

```
proto/mise/household/v1/people.proto        PeopleService, Person, HouseholdRole, Absence (+ requests)
proto/mise/household/v1/food_warning.proto  FoodWarning, FoodWarningKind (no imports)
proto/mise/plans/v1/plans.proto             MealEntry 18, 26–30; SetMealEntryEaters
src/Mise.Server/
  Data/HouseholdEntities.cs                 PersonEntity, AbsenceEntity, MealEntryEaterEntity
  Data/PlanEntities.cs                      MealEntryEntity: PortionsTaken, ServingsOverride, Eaters; MealVoteEntity.PersonId
  Data/MiseDbContext.cs, Data/Migrations/*_People.cs, *_AbsencesAndVoters.cs, *_WhoIsEating.cs
  Household/PeopleRules.cs                  validation, name keys, portions, colours, absence notes (pure)
  Household/PersonClaims.cs                 sign-in → first name/role; which person to claim (pure)
  Household/PersonDirectory.cs              claim-or-create the caller's person (DB, scoped)
  Household/FoodWarnings.cs                 allergy/dislike matching (pure)
  Household/PeopleGrpcService.cs
  Household/ClaimOnSignIn.cs                OIDC OnTokenValidated → ClaimMyPerson
  Plans/WhoIsEating.cs                      eaters and servings for one slot (pure)
  Plans/FreezerPortions.cs                  portions-taken adjustment (pure)
  Plans/MealServings.cs                     resolves servings/eaters/warnings for entries; freezer reconcile (DB, scoped)
  Plans/MealPlanGrpcService.cs              eaters, computed servings, SetMealEntryEaters, voter people, warnings
  Infrastructure/RpcErrors.cs               + PermissionDenied
  Auth/AuthSetup.cs                         + OIDC event
  Web/MiseApiClient.cs                      + people, absences, warnings, eaters
  Web/PeopleText.cs, HomeText.cs, EatersText.cs, WarningText.cs   copy (pure)
  Web/PlanModel.cs                          + People, Absences on PlanModel / DayPanelModel
  Web/WebEndpoints.cs                       people, out, absences toggle, eaters endpoints
  Web/AppNav.cs                             + People
  Web/Components/Pages/People.razor, PersonEdit.razor, PlanOut.razor, PlanEaters.razor
  Web/Components/Household/PeopleList.razor, PeopleTable.razor, PersonForm.razor, PersonSignIn.razor, PersonEditPanel.razor
  Web/Components/Plan/WhosHome.razor, MarkOutPanel.razor, EatersPanel.razor, EatersLine.razor, FoodAlerts.razor
  Web/Components/Ui/PersonCheck.razor       checkbox person tile (no-JS who's eating)
  Web/Components/Pages/RecipeView.razor     + who's eating card and warnings
  wwwroot/css/mise.css                      + people/who's-home bits
tests/Mise.UnitTests/Household/*Tests.cs, Plans/WhoIsEatingTests.cs, Plans/FreezerPortionsTests.cs, Web/*TextTests.cs, Ui/People*Tests.cs
tests/Mise.IntegrationTests/PeopleApiTests.cs, AbsencesApiTests.cs, WhoIsEatingApiTests.cs, FreezerEatersApiTests.cs, FoodWarningsApiTests.cs
tests/Mise.EndToEndTests/PeopleJourneyTests.cs, WhosHomeJourneyTests.cs, EatersJourneyTests.cs, AllergyJourneyTests.cs
```

**Shared-household testing rule.** Integration tests in the `mise` collection share one database and run one at a time, and every e2e sign-in creates a person. So: tests create their own people with unique names (`"Ivo" + tag`) and pass **explicit `eater_ids`** wherever an exact servings value is asserted; a test about "everyone" reads `ListPeople` (and the absences) first and computes the expectation from it. E2E tests assert "everyone" counts with patterns (`\d+ of \d+ home`) and use unique, real-word-shaped foods (`"zorbnuts" + tag`). Existing tests that assert a *default* servings value (grep `servings` in `tests/`) are updated in Task 3 to pass explicit servings or eaters.

---

### Task 1: People and claiming on sign-in (API)

**Files:**
- Create: `proto/mise/household/v1/people.proto`; `src/Mise.Server/Data/HouseholdEntities.cs`; migration `People`; `Household/PeopleRules.cs`, `Household/PersonClaims.cs`, `Household/PersonDirectory.cs`, `Household/PeopleGrpcService.cs`, `Household/ClaimOnSignIn.cs`
- Modify: `Data/MiseDbContext.cs`, `Program.cs` (map service, register `PersonDirectory` scoped), `Auth/AuthSetup.cs` (`oidc.Events.OnTokenValidated = ClaimOnSignIn.HandleAsync`), `Web/MiseApiClient.cs` (+ `AccessTokenHandler` must not overwrite an `Authorization` header already on the request), `deploy/mock-oidc.json` (test mapping), `tests/Mise.IntegrationTests/MiseFixture.cs`
- Test: `tests/Mise.UnitTests/Household/PeopleRulesTests.cs`, `Household/PersonClaimsTests.cs`; `tests/Mise.IntegrationTests/PeopleApiTests.cs`

**Interfaces:**
- Produces (proto, `package mise.household.v1; option csharp_namespace = "Mise.Contracts.Household.V1";`):
  ```proto
  service PeopleService {
    rpc ListPeople    GET    /v1/people                          -> ListPeopleResponse { repeated Person people = 1; }  // parents first, then by create time
    rpc GetPerson     GET    /v1/people/{id}                     response_body "person"
    rpc CreatePerson  POST   /v1/people          body "person"   response_body "person"   // Parent
    rpc UpdatePerson  PUT    /v1/people/{person.id} body "person" response_body "person"  // Parent
    rpc DeletePerson  DELETE /v1/people/{id}                                            // Parent; not yourself
    rpc ClaimMyPerson POST   /v1/people:claim    body "*"        response_body "person"   // any member; idempotent
    rpc UnlinkPerson  POST   /v1/people/{id}:unlink body "*"     response_body "person"   // Parent
    rpc LinkPerson    POST   /v1/people/{id}:link   body "*"     response_body "person"   // Parent; request has from_person_id
    rpc MergePeople   POST   /v1/people/{id}:merge  body "*"     response_body "person"   // Parent; request has other_id (removed)
  }
  enum HouseholdRole { HOUSEHOLD_ROLE_UNSPECIFIED = 0; HOUSEHOLD_ROLE_PARENT = 1; HOUSEHOLD_ROLE_CHILD = 2; }
  message Person {
    string id = 1; string name = 2; HouseholdRole role = 3;
    double portion = 4;                 // 0.5, 0.75, 1 or 1.5
    repeated string allergies = 5; repeated string dislikes = 6;
    int32 avatar_colour = 7;            // 1–5 (p1–p5); 0 on create = least used; 0 on update = keep
    int32 age = 8;                      // optional, 0 = not given
    bool signed_in = 9;                 // output: linked to a sign-in
    string sign_in_name = 10;           // output: the sign-in's display name when it was linked
    bool is_me = 11;                    // output: linked to the caller
    google.protobuf.Timestamp create_time = 12;
  }
  ```
  Wrap every response (`GetPersonResponse{person}` …) as `plans.proto` does. Describe the household-role vs permission split in the `role` comment ("Describes the person and sets defaults; what someone may do comes from their sign-in.").
- Produces (C#):
  - `PersonEntity { Guid Id; string Name; string NameKey; short Role; decimal Portion; string[] Allergies; string[] Dislikes; short AvatarColour; short? Age; string? Subject; string SubjectName; bool ClaimableByName = true; DateTimeOffset CreatedAt, UpdatedAt; }` → table `people`: unique `name_key`, unique `subject` (filtered `subject IS NOT NULL`), `portion numeric(3,2)`, checks `role BETWEEN 1 AND 2`, `portion IN (0.5, 0.75, 1, 1.5)`, `avatar_colour BETWEEN 1 AND 5`, `age IS NULL OR age BETWEEN 0 AND 120`.
  - `public static class PeopleRules { public const int NameMax = 40, FoodMax = 40, FoodsMax = 20; public static readonly decimal[] Portions = [0.5m, 0.75m, 1m, 1.5m]; public static Dictionary<string,string> Validate(Person p); public static IReadOnlyList<string> CleanFoods(IEnumerable<string> foods); public static string NameKey(string name); public static decimal DefaultPortion(HouseholdRole role); public static int NextColour(IEnumerable<int> used); }`. Messages keyed by proto field: `name` "Give the person a name." / "Keep the name to 40 characters." / (handler, on duplicate key) "Someone in the household is already called {name}."; `role` "Choose parent or child."; `portion` "Choose a portion: ½, ¾, 1 or 1½."; `allergies`/`dislikes` "Keep each one to 40 characters." / "That's a lot: keep it to 20."; `age` "Give an age from 0 to 120, or leave it blank."; `avatar_colour` "Choose a colour from 1 to 5." `CleanFoods` trims, collapses spaces, drops empties, de-duplicates ignoring case (keeps the first casing). `NameKey` = trimmed, lower-cased (invariant), single-spaced. `NextColour` = the least-used of 1–5, lowest first.
  - `public sealed record SignIn(string Subject, string DisplayName, string FirstName, HouseholdRole Role);`
    `public sealed record ClaimablePerson(Guid Id, string Name, bool Linked, bool ClaimableByName, DateTimeOffset CreatedAt);`
    `public static class PersonClaims { public static SignIn? Read(ClaimsPrincipal user); public static Guid? PickToClaim(string firstName, IEnumerable<ClaimablePerson> people); public static string NewName(string firstName, IReadOnlySet<string> takenKeys); public static string FirstWord(string name); }` — see Calls 1–2. `Read` takes `sub` (else `NameIdentifier`; none → null), and the role from `mise_role` (parent if present, else child).
  - `public sealed class PersonDirectory(MiseDbContext db, TimeProvider clock) { public Task<PersonEntity> EnsureCallerAsync(ClaimsPrincipal user, CancellationToken ct); public static string? SubjectOf(ClaimsPrincipal user); }` — linked → return; else in a transaction lock the people table rows (`SELECT … FOR UPDATE` on candidates), claim or create; on a unique violation of `subject` (a concurrent first sign-in) re-read and return the winner. No subject → `RpcErrors.PermissionDenied("Sign in again.")`.
  - `MiseApiClient`: `ListPeopleAsync`, `GetPersonAsync(id)` (null on 404), `CreatePersonAsync`, `UpdatePersonAsync`, `DeletePersonAsync`, `ClaimMyPersonAsync(string? accessToken = null)`, `UnlinkPersonAsync(id)`, `LinkPersonAsync(id, fromPersonId)`, `MergePeopleAsync(id, otherId)`.
  - `RpcErrors.PermissionDenied(string message)` (StatusCode.PermissionDenied; transcoding renders 403, which `MiseApiClient` already maps to `ApiForbiddenException`).
  - `MiseFixture.ApiClientAsync(string role, string subject)`: a bearer token whose `sub` and `name` are `subject`. Add to `deploy/mock-oidc.json` (the tests already use its scope mappings) a mapping on scope `person` (`roles: ["parent"]`) and `kidperson` (`roles: ["child"]`) with `"sub": "${clientId}", "name": "${clientId}"`, requesting with `client_id = subject` (spaces allowed, form-encoded). Check that mock-oauth2-server 8.1.0 expands `${clientId}`; if it doesn't, add a handful of fixed subjects instead and note it.

- [x] **Step 1: Proto.** Write `people.proto` as above with full comments; `buf lint`.

- [x] **Step 2: Write the failing unit tests**

```csharp
// PeopleRulesTests
[Fact] public void A_person_needs_a_name_of_at_most_40();          // "" → name; 41 chars → name; 40 → ok
[Theory] [InlineData(0.5, true)] [InlineData(0.75, true)] [InlineData(1, true)] [InlineData(1.5, true)] [InlineData(0.6, false)] [InlineData(2, false)]
public void Portions_are_a_half_three_quarters_one_or_one_and_a_half(double portion, bool ok);
[Fact] public void Foods_are_trimmed_and_deduplicated_ignoring_case(); // [" Peanuts ", "peanuts", "", "sesame  seeds"] → ["Peanuts", "sesame seeds"]
[Fact] public void Foods_are_capped();                              // 41-char food → allergies; 21 foods → dislikes
[Fact] public void New_people_get_the_least_used_colour();          // used [1,2,3,4,5,1] → 2; [] → 1
[Fact] public void Parents_default_to_a_full_portion_children_to_three_quarters();
// PersonClaimsTests
[Fact] public void The_first_name_comes_from_given_name_then_name_then_username(); // given_name "Ella" wins; name "Ella Smith" → "Ella"; only preferred_username "kid-ella" → "kid-ella"
[Fact] public void Parent_role_wins_when_both_are_present();
[Fact] public void A_sign_in_without_a_subject_reads_as_null();
[Fact] public void The_oldest_matching_unlinked_person_is_claimed(); // two "Sam" (unlinked) → older id; "sam smith" vs "SAM" matches
[Fact] public void Linked_or_unclaimable_people_are_never_claimed_by_name();
[Fact] public void A_clashing_new_name_gets_a_number();             // taken {"sam","sam 2"} → "Sam 3"
```

- [x] **Step 3: Run to fail** (`dotnet test tests/Mise.UnitTests --filter "FullyQualifiedName~Household"`), then implement `PeopleRules` and `PersonClaims`. PASS.

- [x] **Step 4: Entities, mapping, migration `People`, `PersonDirectory`, `PeopleGrpcService`, `ClaimOnSignIn`, client methods.** `DeletePerson`/`MergePeople` refuse the caller's own person (FAILED_PRECONDITION "You can't remove yourself."). `LinkPerson`: target must have no sign-in and `from` must have one (FAILED_PRECONDITION otherwise); moves `Subject`/`SubjectName`, leaves `from` unlinked and unclaimable. `UnlinkPerson` clears the sign-in and sets `ClaimableByName = false`. `MergePeople` per Call 4 (this task: sign-in and foods; Tasks 2–4 extend it). `ClaimOnSignIn.HandleAsync(TokenValidatedContext)` resolves `MiseApiClient` from `context.HttpContext.RequestServices` and calls `ClaimMyPersonAsync(context.TokenEndpointResponse?.AccessToken)`, logging (not throwing) any failure except cancellation.

- [x] **Step 5: Integration tests**

```csharp
// PeopleApiTests (each test tags its names with a fresh suffix)
[Fact] Parents_create_update_and_delete_people();       // create {name "Ivo{tag}", role CHILD, portion 0.75, allergies [" Peanuts ","peanuts"]} → allergies ["Peanuts"], avatarColour 1–5, signedIn false; PUT portion 1 → 1; DELETE → GET 404
[Fact] Names_are_unique_ignoring_case();                // "ivo{tag}" again → 400 field "name"
[Fact] Children_read_people_but_cannot_change_them();   // child GET /v1/people 200; POST 403; PUT 403
[Fact] Portion_must_be_one_of_the_four();               // 0.6 → 400 field "portion"
[Fact] Claiming_links_the_unlinked_person_with_the_same_first_name(); // parent creates "Ivo{tag}"; client subject "Ivo{tag} Smith" POST /v1/people:claim → that id, signedIn, isMe, signInName "Ivo{tag} Smith"
[Fact] Claiming_twice_returns_the_same_person();
[Fact] Claiming_with_no_match_creates_a_person_from_the_sign_in(); // kidperson subject "Zia{tag}" → name "Zia{tag}", role CHILD, portion 0.75
[Fact] An_unlinked_person_is_not_claimed_by_name_again(); // claim, unlink, claim → a new person "Ivo{tag} 2"
[Fact] Link_moves_a_sign_in_to_another_person();        // A signed in, B not; POST B:link {fromPersonId A} → B signedIn, A not; claim as that subject → B
[Fact] Merge_keeps_one_person_with_both_lists_of_foods_and_the_sign_in(); // A {allergies [peanuts]}, B signed in {dislikes [olives]}; A:merge {otherId B} → A signedIn, allergies [peanuts], dislikes [olives]; GET B 404
[Fact] Merging_two_signed_in_people_is_refused();       // 400 FAILED_PRECONDITION message "Both have a sign-in. Unlink one first."
[Fact] You_cannot_remove_yourself();                    // parent claims, DELETE own id → FAILED_PRECONDITION
```
Run with the rest of the integration project: PASS.

- [x] **Step 6: Build, verdicts, commit.** Clean build, `buf lint`, `buf breaking`; `scripts/test.sh unit` and `scripts/test.sh integration`; record verdicts. `git commit -m "People: household members, portions and foods, claimed by sign-in"` (+ trailer).

**Notes (Task 1, as built):**
- Claiming serialises on a transaction-scoped advisory lock (`pg_advisory_xact_lock`) rather than `SELECT … FOR UPDATE` on candidate rows: row locks can't stop two first sign-ins from both *creating* a person (no rows to lock). A unique violation (a parent saving the same name meanwhile, or another instance linking the subject) clears the tracker and retries, returning the winner if the subject is now linked.
- `ClaimableByName` has no database default (a `bool` with `HasDefaultValue(true)` makes EF send the default for `false`); the entity defaults it to `true`.
- Age: `0` means "not given" and is stored as `null`, so an age of 0 can't be recorded; validation allows 0–120 as the plan says.
- `MergePeople` keeps every allergy and dislike from both, even past 20: dropping an allergy would be the worse failure. Also refuses merging a person into itself, and `LinkPerson` refuses linking from the same person (FAILED_PRECONDITION).
- `ClaimOnSignIn` skips quietly when the token response has no access token. `AccessTokenHandler` keeps an `Authorization` header already on the request (pinned by `AccessTokenHandlerTests`).
- mock-oauth2-server 8.1.0 does expand `${clientId}` (checked against the container): `deploy/mock-oidc.json` gains scope mappings `kidperson` (child) and `person` (parent), placed before `child`/`parent`, with `sub` and `name` from the client id. They also exist on the deployed mock, which already hands out any subject via interactive login, so no new exposure behind `home-ipallowlist`.
- `MiseFixture.ApiClientAsync(role, subject)` uses those scopes; tokens are cached per scope and client id.
- Verdicts (commit `c0aba27`): `scripts/test.sh unit` launch `4437006176311368432`, `meridian.git.sut-sha` `c0aba273b86619be81db36394d129b438df6f774de299fe618ae06a3f21b5fb4`, **RESULT: NO VERDICT** (no `mise` Meridian project for the key). `scripts/test.sh integration` launch `423204000252843049`, same sut-sha, **RESULT: NO VERDICT** (same reason). Unverified. `dotnet build Mise.slnx` 0 warnings, `buf lint` and `buf breaking` (against `git archive main`) clean.

---

### Task 2: Absences, and votes linked to people (API)

**Files:**
- Modify: `proto/mise/household/v1/people.proto` (absences; imports `mise/plans/v1/plans.proto` for `MealSlot`), `proto/mise/plans/v1/plans.proto` (`voter_ids = 28`), `Data/HouseholdEntities.cs`, `Data/PlanEntities.cs`, `Data/MiseDbContext.cs`; migration `AbsencesAndVoters`; `Household/PeopleRules.cs`, `Household/PersonDirectory.cs`, `Household/PeopleGrpcService.cs`, `Plans/MealPlanGrpcService.cs` (vote, `ToContract`), `Web/MiseApiClient.cs`
- Test: `tests/Mise.UnitTests/Household/PeopleRulesTests.cs`; `tests/Mise.IntegrationTests/AbsencesApiTests.cs`, `MealPlanApiTests.cs` (vote additions)

**Interfaces:**
- Produces (proto):
  ```proto
  rpc SetAbsence   POST /v1/absences       body "absence" response_body "absence"  // parent: anyone; child: only their own person
  rpc ClearAbsence POST /v1/absences:clear body "*"                                // same rule; idempotent
  rpc ListAbsences GET  /v1/absences                                               // start_date, end_date (inclusive, ≤ 62 days)
  message Absence { string person_id = 1; string date = 2; mise.plans.v1.MealSlot slot = 3; string note = 4;  // note ≤ 80, e.g. "At Nan's"
                    string person_name = 5;  /* output */ google.protobuf.Timestamp create_time = 6; }
  message ClearAbsenceRequest { string person_id = 1; string date = 2; mise.plans.v1.MealSlot slot = 3; }
  message ListAbsencesRequest { string start_date = 1; string end_date = 2; }  message ListAbsencesResponse { repeated Absence absences = 1; }
  // plans.proto, MealEntry:
  repeated string voter_ids = 28;  // output: the person behind each of voter_names, in the same order; "" for a vote no person is linked to
  ```
- Produces (C#): `AbsenceEntity { Guid PersonId; DateOnly Date; short Slot; string Note; string CreatedBy; DateTimeOffset CreatedAt; }` → table `absences`, PK `(person_id, date, slot)`, FK to `people` ON DELETE CASCADE, check `slot BETWEEN 1 AND 3`. `MealVoteEntity.PersonId Guid?` FK to `people` ON DELETE SET NULL. `PeopleRules.NoteMax = 80`, `PeopleRules.MaxAbsenceRange = 62`. `MiseApiClient.SetAbsenceAsync(Absence)`, `ClearAbsenceAsync(personId, date, MealSlot)`, `ListAbsencesAsync(string start, string end)`.
- Behaviour:
  - Absence handlers validate `person_id` (unknown → INVALID_ARGUMENT `person_id` "That person isn't in the household."), `date`, `slot`, `note` ("Keep the note to 80 characters."). Not a parent → `PersonDirectory.EnsureCallerAsync`; a different `person_id` → PERMISSION_DENIED "You can only mark yourself out.". `SetAbsence` upserts (`ON CONFLICT … DO UPDATE SET note`). An absence is allowed with no meal planned.
  - `VoteForMealEntry` sets `PersonId` from `EnsureCallerAsync`. `ToContract` shows the linked person's current name in `voter_names` (else the stored name) and fills `voter_ids`.
  - Claiming (in `PersonDirectory`, on link or create) runs `UPDATE meal_votes SET person_id = @p WHERE voter_subject = @sub AND person_id IS NULL`; `LinkPerson` re-points the moved subject's votes; `MergePeople` moves absences (skipping ones the target already has) and votes.

- [x] **Step 1: Proto** additions; `buf lint` (no import cycle: `plans.proto` must not import `people.proto`).
- [x] **Step 2: Unit tests** — `[Fact] Absence_notes_are_capped_at_80()`, `[Fact] Absence_ranges_are_at_most_62_days()` (`PeopleRules.ValidateAbsence(Absence)` / `ValidateRange(DateOnly, DateOnly)`). Run to fail, implement, PASS.
- [x] **Step 3: Entities, migration `AbsencesAndVoters`, handlers, client.**
- [x] **Step 4: Integration tests**

```csharp
// AbsencesApiTests
[Fact] A_parent_marks_anyone_out_and_back_in();        // set {Ivo{tag}, Fri of FreshWeek, DINNER, "At Nan's"} → list for the week has it with personName; set again with "At Gran's" → one absence, new note; clear twice → 200 both, list empty
[Fact] A_child_can_mark_themselves_out();              // kidperson subject claims; sets own absence → 200
[Fact] A_child_cannot_mark_someone_else_out();         // child sets Ivo{tag} → 403; list unchanged; clear someone else → 403
[Fact] An_unknown_person_or_slot_is_refused();         // 400 fields person_id, slot
[Fact] Absence_ranges_are_capped();                    // 63 days → 400
[Fact] Removing_a_person_removes_their_absences();
[Fact] Merging_moves_absences_without_doubling();      // both out Friday dinner, B also Thursday → after merge A has 2
// MealPlanApiTests additions
[Fact] A_vote_records_who_voted_as_a_person();         // child votes → voterIds[0] == child's person id; rename the person → voterNames shows the new name
[Fact] Earlier_votes_link_when_their_sign_in_is_claimed(); // insert a meal_votes row (subject S, person_id null) through Factory.Services' MiseDbContext; claim as S → GetWeek voterIds has the new person
```
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh integration`. `git commit -m "Absences, and votes linked to the people who cast them"` (+ trailer).

**Notes (Task 2, as built):**
- `PeopleRules` also gained `AbsenceKeyErrors(personId, date, slot)` (shared by Set and Clear) and `NotInHousehold`. A malformed `person_id` is the same INVALID_ARGUMENT `person_id` as an unknown one. Unknown dates are "Give the date as YYYY-MM-DD.", a bad range is `end_date` "Give a range of at most 62 days." / "End the range on or after its start." (62 days inclusive is allowed; 63 is refused).
- Permission comes before existence: a non-parent is checked against their own (claimed) person first, so a child never learns whether someone else's id exists; a parent naming an unknown person gets 400 `person_id`. `ClearAbsence` refuses an unknown person too (otherwise idempotent).
- `ListAbsences` orders by date, slot, then the household's order (parents first, then by when they were added); the proto says so.
- `SetAbsence` upserts with raw SQL `ON CONFLICT … DO UPDATE SET note`, so re-marking keeps the original `create_time`. Notes are trimmed. `created_by` is the caller's subject.
- `VoteForMealEntry` resolves the voter's person **before** loading the entry, because claiming may clear the change tracker on a retry.
- Existing `MealPlanApiTests` asserted `voterNames == ["Test Child"]`/`["Test Parent"]`; voter names are now the person's name, so they compare with the name `ClaimMyPerson` returns.
- Web: `PlanLinks.Voters` still marks "(your vote)" by comparing a voter name with the sign-in's display name. Now that names come from people, that only matches while the person's name equals the sign-in name; switching it to `voter_ids` against the caller's person belongs with the web tasks (6–7).
- Verdicts (commit `663a8d1`): `scripts/test.sh unit` launch `874472176388102562`, `meridian.git.sut-sha` `663a8d140f7f22b9200db703810183d66876583d925a97c97f1f711aa14606a2`, **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). `scripts/test.sh integration` launch `251944886689929677`, same sut-sha, **RESULT: NO VERDICT** (same reason). Unverified. `dotnet build Mise.slnx` 0 warnings; `buf lint` and `buf breaking` (against `git archive main`) clean.

---

### Task 3: Who's eating and servings worked out on read (API)

**Files:**
- Modify: `proto/mise/plans/v1/plans.proto`; `Data/PlanEntities.cs` (rename `Servings` → `PortionsTaken`, add `ServingsOverride`, `Eaters`), `Data/HouseholdEntities.cs` (`MealEntryEaterEntity`), `Data/MiseDbContext.cs`; migration `WhoIsEating`; `Plans/MealPlanGrpcService.cs`; `Household/PeopleGrpcService.cs` (merge re-points eaters); `Program.cs` (register `MealServings` scoped); `Web/MiseApiClient.cs`; existing tests that assert default servings
- Create: `Plans/WhoIsEating.cs`, `Plans/MealServings.cs`
- Test: `tests/Mise.UnitTests/Plans/WhoIsEatingTests.cs`; `tests/Mise.IntegrationTests/WhoIsEatingApiTests.cs`

**Interfaces:**
- Produces (proto, `MealEntry`; replace the `// 18 is reserved…` comment):
  ```proto
  // Who's eating, as a parent chose. Empty means everyone home who isn't named on another planned
  // meal in the same day and slot. People out for the meal are left out on read.
  repeated string eater_ids = 18;
  repeated string eating_ids = 26;   // output: who is actually eating, after absences and defaults
  bool servings_fixed = 27;          // output: servings were typed by a parent and don't follow who's eating
  int32 servings_needed = 30;        // output: the servings who's eating works out to (portions, rounded up)
  // (29 is used by Task 5, 28 by Task 2)
  rpc SetMealEntryEaters(SetMealEntryEatersRequest) returns (SetMealEntryEatersResponse) {
    post: "/v1/meal-entries/{id}:eaters" body: "*" response_body: "entry" }   // Parent
  message SetMealEntryEatersRequest { string id = 1; repeated string eater_ids = 2; int32 servings = 3; } // servings 0 = work it out
  ```
  Rewrite the comment on `servings` (6): "How many it serves: typed by a parent (kept as given), else worked out from who's eating: their portions added up and rounded up. 0 on create means work it out. For a planned freezer meal, the portions taken from the batch."
- Produces (C#):
  ```csharp
  public sealed record Diner(Guid Id, decimal Portion);
  public sealed record SlotMeal(Guid Id, MealEntryStatus Status, IReadOnlyCollection<Guid> EaterIds, int? ServingsOverride, int FallbackServings); // in create order
  public sealed record Eating(IReadOnlyList<Guid> PersonIds, int Needed, int Servings, bool Fixed);
  public static class WhoIsEating
  {
      public static IReadOnlyDictionary<Guid, Eating> Resolve(IReadOnlyList<SlotMeal> slot, IReadOnlyList<Diner> household, IReadOnlySet<Guid> away);
      public static int ServingsFor(IEnumerable<decimal> portions); // ceil(Σ); 0 for none
  }
  public sealed class MealServings(MiseDbContext db, TimeProvider clock, IConfiguration configuration)
  {
      /// Eating for each given entry, loading the people, the absences and every other entry in their days and slots.
      public Task<IReadOnlyDictionary<Guid, Eating>> ResolveAsync(IReadOnlyCollection<MealEntryEntity> entries, CancellationToken ct);
  }
  ```
  `Resolve` (Call 6–7): home = household (in its order) minus `away`; named = union of explicit eaters of PLANNED meals; explicit → explicit ∩ home (household order); empty → home − named; `Needed` = household empty ? `FallbackServings` : `ServingsFor(portions)`; `Servings` = override ?? Needed. `FallbackServings` = recipe servings for RECIPE, 4 for LEFTOVERS/TAKEAWAY, `PortionsTaken` for FREEZER.
- Entities and migration `WhoIsEating`: table `meal_entry_eaters (entry_id, person_id)` PK both, FKs ON DELETE CASCADE; `meal_entries.servings_override int NULL` (check 1–100); `meal_entries.portions_taken int NOT NULL DEFAULT 0` (check 0–100). In the migration, before dropping: `UPDATE meal_entries SET servings_override = servings, portions_taken = CASE WHEN kind = 2 THEN servings ELSE 0 END;` (Call 8), then drop `ck_meal_entries_servings` and the `servings` column. The C# rename makes every old reader a compile error: route each one through `MealServings`.
- Handler behaviour:
  - Create: validate `eater_ids` (de-duplicated; unknown → INVALID_ARGUMENT `eater_ids` "Someone on the list isn't in the household any more."; > 20 → same field), store them, `servings > 0` → `ServingsOverride`. Freezer create: target = override ?? the resolved Needed with the new entry in its slot; batch empty → the existing "There's no … left" refusal; override > batch → the existing refusal; else `PortionsTaken = Math.Min(target, batch.Portions)` and take that many.
  - GetWeek / every `ContractAsync`: `servings` = Eating.Servings (planned freezer: `PortionsTaken`), `eating_ids`, `servings_fixed`, `servings_needed`, `eater_ids`.
  - GetShoppingList: pass each planned recipe's and planned leftovers' resolved `Servings` into `ShoppingCandidate`; leave out recipes whose servings to buy come to 0.
  - `SetMealEntryEaters` (Parent): not SKIPPED (FAILED_PRECONDITION "That meal was skipped."); replaces eaters and override. A planned uncooked FREEZER meal moves portions by the difference (`TakeFromFreezerAsync` for more, refusing when short; return for fewer).
  - Choose / Delete / Skip / Move: use `PortionsTaken` where they used `Servings` (choose takes the resolved target, capped by the refusal as create does).
  - `MergePeople`: re-point `meal_entry_eaters` rows (skip duplicates).
- `MiseApiClient.SetMealEntryEatersAsync(string id, IEnumerable<string> eaterIds, int servings)`.

- [x] **Step 1: Proto**; `buf lint`, `buf breaking` (removing the comment is fine; no field changes type).
- [x] **Step 2: Write the failing unit tests**

```csharp
// WhoIsEatingTests (household Mum 1, Dad 1, Ella 0.75, Sam 0.5 — the sample, 3¼ portions)
[Fact] public void Everyone_home_eats_and_portions_round_up();           // one planned, empty eaters → 4 people, Needed 4
[Fact] public void People_out_are_left_out();                             // Ella away → Mum, Dad, Sam; Needed 3 (2½ → 3)
[Fact] public void Named_eaters_eat_and_the_rest_default_onto_the_other_meal(); // A empty, B [Ella, Sam] → A: Mum, Dad (2); B: Ella, Sam (2, from 1¼)
[Fact] public void Explicit_eaters_who_are_out_are_dropped();             // B [Ella, Sam], Sam away → B: Ella (1)
[Fact] public void Typed_servings_win();                                  // override 6 → Servings 6, Fixed, Needed 4
[Fact] public void Candidates_default_to_everyone_not_on_a_planned_meal(); // planned [Ella]; candidate empty → Mum, Dad, Sam
[Fact] public void Nobody_home_serves_nobody();                           // all away → PersonIds empty, Needed 0, Servings 0
[Fact] public void An_empty_household_uses_the_fallback();                // household [] → Needed = FallbackServings (6)
```
- [x] **Step 3: Run to fail**, implement `WhoIsEating`. PASS.
- [x] **Step 4: Entities, migration, `MealServings`, handlers, client.** Then fix the existing tests that relied on default servings (integration and e2e: give them explicit servings or eaters) and run the unit and integration projects.
- [x] **Step 5: Integration tests**

```csharp
// WhoIsEatingApiTests (people A 1, B 0.75, C 0.5 created per test; dinners in FreshWeek())
[Fact] Servings_follow_the_eaters_portions();                 // eaterIds [A,B,C] → servings 3, servingsNeeded 3, eatingIds [A,B,C], servingsFixed false
[Fact] An_absent_eater_is_left_out_and_servings_drop();        // C out → servings 2, eatingIds [A,B]; clear → 3
[Fact] Typed_servings_win_over_who_is_eating();                // servings 6 → 6, servingsFixed, servingsNeeded 3
[Fact] Empty_eaters_means_everyone_home_not_on_another_meal(); // read ListPeople + absences first; dinner 1 empty, dinner 2 [A] → dinner 1 eatingIds == everyone − A − anyone out
[Fact] The_shopping_list_buys_for_who_is_eating();             // recipe serves 4, "400 g flour{tag}"; eaters [A,B] → 200 g; B out → 100 g
[Fact] A_meal_nobody_is_home_for_is_left_off_the_shopping_list(); // eaters [A]; A out → servings 0, flour{tag} absent
[Fact] Leftovers_add_their_eaters_servings_to_the_source();     // roast eaters [A,B,C] (3); leftovers next day eaters [A] → shopping for 4 servings
[Fact] Setting_eaters_changes_servings();                      // :eaters [A] → servings 1; [] + servings 5 → 5 fixed; unknown id → 400 eater_ids; child → 403
[Fact] Merging_people_merges_their_meals();                    // dinner [A], merge B into A … B in eaterIds becomes A, no duplicates
```
- [x] **Step 6: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh integration`, and `scripts/test.sh e2e` (the servings defaults moved). `git commit -m "Who's eating: eaters per meal, servings worked out from portions and who's home"` (+ trailer).

**Notes (Task 3, as built):**
- Migration correction: `portions_taken` is copied from `servings` only for **planned** freezer meals (`kind = 2 AND status = 1`); candidates and skipped meals held no portions (skip had already put them back). Every entry still gets `servings_override = servings`. Skipping a freezer meal now also sets its `PortionsTaken` to 0.
- `MealServings.ResolveAsync` reads what's saved, so handlers save first and then resolve (create saves the new entry, then works out a planned freezer meal's target with it in its slot). Fallbacks with an empty household: recipe servings; 4 for leftovers and takeaway (`MealServings.DefaultServings`); a planned freezer meal's `PortionsTaken`; a freezer option up to 4 of what's left (the old default). Skipped meals don't take eaters from the others in their slot.
- `servings_needed` for a planned freezer meal is its target (typed servings, else who's eating), ready for Task 4's "3 portions for 4". Freezer create/choose refuse an empty batch or typed servings above it (create: INVALID_ARGUMENT `servings`, as before; choose: FAILED_PRECONDITION); otherwise they take `min(target, batch)`. `SetMealEntryEaters` locks the row and refuses when more portions are needed than are left.
- `eater_ids` validation: an id that isn't a UUID or isn't a person → `eater_ids` "Someone on the list isn't in the household any more."; more than 20 → `eater_ids` "That's a lot: keep it to 20.".
- Removing a person cascades their `meal_entry_eaters` rows; a meal whose only named eater is removed goes back to "everyone else home". Task 4 reconciles freezer portions after that.
- Existing tests that relied on default servings now type them (`MealPlanApiTests` cake, `LeftoversApiTests` sources and leftovers (renamed `Leftovers_count_across_the_week_boundary`), e2e Board roast, Plan tart, AddMeal roast) or assert `servings == servingsNeeded` and not fixed (`MealPlanApiTests` goulash, `MealKindsApiTests`). Extra tests: `A_candidates_eaters_do_not_take_people_off_a_planned_meal`, `Servings_are_portions_added_up_and_rounded_up`, `A_skipped_meal_keeps_its_eaters`.
- Web copy left for Task 8: the add sheet's hints still say "Leave as is for the recipe's servings" / "Leave empty for up to 4", and leftovers pre-fill 4 servings (which now becomes typed servings). Empty servings now means "work it out from who's eating".
- Verdicts (commit `db915e1`): `scripts/test.sh unit` launch `955512654748599659`, `scripts/test.sh integration` launch `617896091469828089`, `scripts/test.sh e2e` launch `2965777388412710699`, all `meridian.git.sut-sha` `db915e15e64c67f8cb9cf13aca3d74ec334354a2376ca50db30399d637263039`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings; `buf lint` and `buf breaking` (against `git archive main`) clean.

---

### Task 4: Freezer portions follow who's eating (API)

**Files:**
- Create: `Plans/FreezerPortions.cs`
- Modify: `Plans/MealServings.cs`, `Plans/MealPlanGrpcService.cs`, `Household/PeopleGrpcService.cs`
- Test: `tests/Mise.UnitTests/Plans/FreezerPortionsTests.cs`; `tests/Mise.IntegrationTests/FreezerEatersApiTests.cs`

**Interfaces:**
- Produces: `public static class FreezerPortions { public static int Adjust(int taken, int target, int inBatch); }` — `target <= taken` → `target`; else `taken + Math.Min(target - taken, inBatch)`; never below 0.
- `MealServings.ReconcileFreezerAsync(IEnumerable<(DateOnly Date, short Slot)> slots, CancellationToken ct)` and `MealServings.ReconcileFreezerFromTodayAsync(CancellationToken ct)`: for PLANNED, uncooked FREEZER entries with no override, dated today or later (`Weeks.Today(clock, configuration)`), in the given slots: resolve the target, compute `Adjust`, and move the difference between the entry and its batch with guarded updates (`WHERE portions >= n`, as `TakeFromFreezerAsync`). Runs inside the caller's transaction.
- Call sites: `SetAbsence`/`ClearAbsence` (that slot); Create, Delete, Choose, Skip, `SetMealEntryEaters` (the slot: siblings' "everyone else" changes); Move (every old and new slot moved); `UpdatePerson` when the portion changed, `DeletePerson`, `MergePeople` (`FromToday`).
- Output: a planned freezer meal's `servings` is `PortionsTaken` and `servings_needed` its target, so the UI can say "3 portions for 4" (Task 8).

- [x] **Step 1: Unit tests**

```csharp
[Fact] public void Fewer_eaters_put_portions_back();       // Adjust(4, 2, 0) == 2
[Fact] public void More_eaters_take_what_is_left();         // Adjust(2, 4, 1) == 3; Adjust(2, 4, 5) == 4
[Fact] public void Nobody_eating_takes_nothing();           // Adjust(3, 0, 0) == 0
```
Run to fail, implement, PASS.
- [x] **Step 2: Reconcile and call sites.**
- [x] **Step 3: Integration tests**

```csharp
// FreezerEatersApiTests (batch "Soup{tag}" 5 portions; people A 1, B 1; dinner today+1)
[Fact] Going_out_puts_portions_back();               // plan freezer eaters [A,B] → servings 2, batch 3; B out → servings 1, batch 4; clear → 2, batch 3
[Fact] Coming_home_takes_only_what_is_left();        // batch 3; B out; plan freezer eaters [A,B] → servings 1, batch 2; take the other 2 portions out via the freezer API (batch 0); clear B's absence → servings 1, servingsNeeded 2, batch 0 (never negative)
[Fact] Explicit_eaters_are_refused_when_the_freezer_is_short(); // batch 1 left, :eaters needing 2 more → 400 FAILED_PRECONDITION "Only 1 portion of Soup{tag} left in the freezer."
[Fact] Typed_cooked_and_past_meals_are_left_alone(); // override 3; cooked; yesterday's → absences change nothing in the batch
[Fact] A_second_meal_in_the_slot_shrinks_the_first(); // freezer dinner empty eaters (A,B and others home); add recipe dinner [A] → freezer servings drop by A's portion, batch up
```
- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh integration`. `git commit -m "Freezer meals give back or take portions as who's eating changes"` (+ trailer).

**Notes (Task 4, as built):**
- `FreezerPortions.Adjust` also clamps a negative target or batch to 0 (extra unit tests `An_empty_batch_takes_nothing_more`, `It_never_goes_below_nothing`).
- `MealServings.ReconcileFreezerAsync` / `ReconcileFreezerFromTodayAsync` load the adjustable meals tracked (so a caller's tracked entry is the same instance), lock each batch row `FOR UPDATE` in id order, then move each meal's difference with a guarded `ExecuteUpdate` (`WHERE portions >= n`, put-backs capped at 100) and save `PortionsTaken`. A batch that has been deleted is left alone. The target is who's eating's `Needed`; with an empty household that is the meal's own `PortionsTaken`, so nothing moves.
- Call sites: `SetAbsence`/`ClearAbsence` now run in a transaction with the reconcile; Create, Delete, Choose, Skip and `SetMealEntryEaters` reconcile their slot (an explicit freezer change runs first, so its own entry is already at target); Move reconciles every slot a meal left or landed in; `UpdatePerson` (portion changed), `DeletePerson` and `MergePeople` reconcile from today, in a transaction.
- Extra integration tests: `Removing_someone_puts_their_portion_back`, `A_smaller_portion_puts_some_back`. Dates are far-future weeks from 2041 (today or later); the past meal is in 2020.
- Verdicts (commit `b4436b1`): `scripts/test.sh unit` launch `633679200709213648`, `scripts/test.sh integration` launch `1857400950744540572`, both `meridian.git.sut-sha` `b4436b1437b9db51d23c5fb07daec237687c4b0ae00f2e79f7c39528117f9df8`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings; no proto changes (`buf lint` clean).

---

### Task 5: Allergy and dislike warnings (API)

**Files:**
- Create: `proto/mise/household/v1/food_warning.proto`; `Household/FoodWarnings.cs`
- Modify: `people.proto` (`ListFoodWarnings`), `plans.proto` (imports `food_warning.proto`; `MealEntry.warnings = 29`), `Household/PeopleGrpcService.cs`, `Plans/MealServings.cs` + `MealPlanGrpcService.cs` (warnings on entries), `Web/MiseApiClient.cs`
- Test: `tests/Mise.UnitTests/Household/FoodWarningsTests.cs`; `tests/Mise.IntegrationTests/FoodWarningsApiTests.cs`

**Interfaces:**
- Produces (proto):
  ```proto
  // food_warning.proto, package mise.household.v1 (no imports)
  enum FoodWarningKind { FOOD_WARNING_KIND_UNSPECIFIED = 0; FOOD_WARNING_KIND_ALLERGY = 1; FOOD_WARNING_KIND_DISLIKE = 2; }
  message FoodWarning { string recipe_id = 1; string person_id = 2; string person_name = 3; FoodWarningKind kind = 4;
                        string food = 5;                    // as the person's list has it, e.g. "peanuts"
                        repeated string ingredients = 6; }  // the recipe's ingredient names it matched
  // people.proto
  rpc ListFoodWarnings GET /v1/food-warnings  // recipe_ids (repeated, ≤ 200), person_ids (repeated; empty = everyone)
  // plans.proto, MealEntry
  repeated mise.household.v1.FoodWarning warnings = 29; // output: for who's eating; from the recipe, the freezer batch's recipe, or the leftovers' meal
  ```
- Produces (C#): `public sealed record PersonFoods(Guid Id, string Name, IReadOnlyList<string> Allergies, IReadOnlyList<string> Dislikes);`
  `public static class FoodWarnings { public static IReadOnlyList<FoodWarning> Find(Guid recipeId, IReadOnlyList<string> ingredientNames, IReadOnlyList<PersonFoods> people); public static bool AllergyMatches(string food, string ingredient); public static bool DislikeMatches(string food, string ingredient); }`. Dislikes: `IngredientMatch.Matches`. Allergies: that, or for a one-word food, any ingredient word ending with the food's (singular) word (Call 11). Order: allergies before dislikes, then person name, then food. One warning per person × food, listing every matched ingredient.
  `MiseApiClient.ListFoodWarningsAsync(IEnumerable<string> recipeIds, IEnumerable<string>? personIds)`.
- Entry warnings: `MealServings` returns warnings alongside `Eating` (loading ingredients for the recipes involved); TAKEAWAY and recipe-less freezer meals have none.

- [x] **Step 1: Unit tests**

```csharp
[Fact] public void Plurals_and_case_are_ignored();                   // "Peanuts" vs ["peanut butter", "crushed peanuts", "chicken"] → one ALLERGY listing both
[Fact] public void A_one_word_allergy_also_matches_the_end_of_a_word(); // "nuts" vs "walnuts" and "peanuts" → match; "nut" vs "nutmeg" → no
[Fact] public void A_longer_allergy_needs_its_words_in_order();      // "pine nuts" vs "toasted pine nuts" → yes; vs "nuts" → no
[Fact] public void Dislikes_match_whole_words_only();                 // "mushrooms" vs "button mushrooms" → yes; "egg" vs "eggplant" → no
[Fact] public void Allergies_come_before_dislikes();
[Fact] public void No_foods_or_no_ingredients_no_warnings();
```
Run to fail, implement, PASS.
- [x] **Step 2: Proto, handler, entry warnings, client.** `buf lint`, `buf breaking`.
- [x] **Step 3: Integration tests**

```csharp
// FoodWarningsApiTests (food words carry the tag: "zorbnuts{tag}")
[Fact] A_recipe_warns_for_the_people_asked_about();        // A allergic to "zorbnuts{tag}", B dislikes "quorn{tag}"; recipe with "zorbnut{tag} butter" and "quorn{tag} pieces" → person_ids [A] → one ALLERGY (ingredients ["zorbnut{tag} butter"]); [B] → one DISLIKE; [] → both
[Fact] A_planned_meal_warns_only_for_who_is_eating();      // eaters [A,B]; A out → no allergy warning on the entry
[Fact] Leftovers_and_freezer_meals_carry_their_recipe_warnings(); // leftovers of it; batch made from it → same warning; takeaway → none
[Fact] Children_can_read_warnings();
```
- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh integration`. `git commit -m "Allergy and dislike warnings for recipes and planned meals"` (+ trailer).

**Notes (Task 5, as built):**
- **Correction: `FoodWarning` lives in `mise.plans.v1`**, at `proto/mise/plans/v1/food_warning.proto` (C# `Mise.Contracts.Plans.V1.FoodWarning`), not `mise.household.v1`. buf v2 STANDARD includes `PACKAGE_NO_IMPORT_CYCLE`, which works on packages, not files: household → plans → household fails lint even with the import-free file. `people.proto` already imports plans for `MealSlot`, so `ListFoodWarningsResponse.warnings` is `repeated mise.plans.v1.FoodWarning`. `MealEntry.warnings = 29` as planned. `buf lint` and `buf breaking` (against a `git archive main` export) are clean.
- **Test data correction:** the plan's `"zorbnuts{tag}"` against `"zorbnut{tag} butter"` can never match (plurals fold at the end of a word, and the tag is there). The tests put the tag in front: `"{tag}zorbnuts"` against `"{tag}zorbnut butter"`. Tasks 6–9 should do the same.
- `FoodWarnings.Find` also skips a dislike that is the same food as one of the person's allergies (one allergy warning only), and blank foods. Extra unit test `A_food_on_both_lists_warns_once_as_an_allergy`.
- `ListFoodWarnings` (Member): `recipe_ids` empty → INVALID_ARGUMENT `recipe_ids` "Name at least one recipe."; a non-UUID → "Give recipes by their ids." (same for `person_ids`); more than 200 → "That's a lot: keep it to 200.". Ids are de-duplicated; unknown recipes and people just give nothing. Warnings come recipe by recipe in the order asked.
- `MealServings.FoodWarningsAsync(recipeIds, personIds?)` loads people and ingredients (people without foods are filtered in memory: EF can't translate predicates over the `text[]` columns) and is shared by `ListFoodWarnings` and `MealServings.WarningsAsync(entries, eating)`, which finds each entry's recipe (`recipe_id ?? freezer batch's recipe ?? leftovers source's recipe`; takeaway skipped) and keeps the warnings for `eating_ids`. `GetWeek` and every single-entry response fill `warnings`. Extra integration test `Asking_with_no_recipe_or_a_bad_id_is_refused`.
- Verdicts (commit `8c71bb0`): `scripts/test.sh unit` launch `968459923465046511`, `scripts/test.sh integration` launch `3257994481168964083`, both `meridian.git.sut-sha` `8c71bb0850c8bd415c3d9cb6eb580f6291d6ea85717078489d7277855e988600`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings.

---

### Task 6: People screens

**Files:**
- Create: `Web/PeopleText.cs`; `Web/Components/Pages/People.razor` (`/people`), `PersonEdit.razor` (`/people/new`, `/people/{Id}/edit`); `Web/Components/Household/PeopleList.razor` (phone rows), `PeopleTable.razor` (desktop `Table`), `PersonForm.razor`, `PersonSignIn.razor`, `PersonEditPanel.razor` (the Panel overlay around the form, as `TakeawayPlaces`/`TakeawayPlaceForm` do)
- Modify: `Web/WebEndpoints.cs`, `Web/AppNav.cs`, `Web/Components/Pages/More.razor` (if it doesn't list from `AppNav.More`), `wwwroot/css/mise.css`
- Test: `tests/Mise.UnitTests/Web/PeopleTextTests.cs`, `Ui/PeopleComponentTests.cs`, `AppNavTests.cs`; `tests/Mise.EndToEndTests/PeopleJourneyTests.cs`, `LayoutSweepTests.cs`

**Interfaces:**
- `public static class PeopleText { public static string Portion(double p); public static string RowSub(Person p); public static string Summary(IReadOnlyList<Person> people); public static string PortionHint(double p); public static string AllergyChip(string food); public static string DislikeChip(string food); }`:
  - `Portion`: 0.5 "½", 0.75 "¾", 1 "1", 1.5 "1½"; sums use the same glyphs ("3¼", "2½").
  - `RowSub`: "Parent, full portion", "Child, 9, ¾ portion", "Parent, 1½ portions", "Child, ½ portion" (no age).
  - `Summary`: none → "Add who eats here and Mise works out how much to cook."; one → "Just one of us: {P} portion(s), so recipes cook for {N}."; more → "All {four} of us is {3¼} portions, so recipes cook for {4}." (number words two–ten, digits above).
  - `PortionHint`: "About half an adult serve." / "About three-quarters of an adult serve." / "An adult serve." / "One and a half adult serves."
  - Chips: "Allergic to peanuts" (`chip chip--danger`), "Doesn't like mushrooms" (`chip`).
- Routes: `/people` (Member), `/people/new`, `/people/{id}/edit` (Parent; full page with the panel open over the list), `GET /people/_edit?id=` (Parent; fragment), `POST /people/save` (Parent; form `Id, Name, Role (1|2), Portion, Age, Allergies, Dislikes` with foods as comma-separated text, Call 12; INVALID_ARGUMENT re-renders the panel with field messages under htmx, or redirects back to the edit page with the values and error without JS, as `/takeaway/save` does; success → `/people` or, under htmx, the list fragment and the panel closed), `POST /people/{id}/delete`, `/people/{id}/unlink`, `/people/{id}/link` (form `From`), `/people/{id}/merge` (form `Other`, `Confirm=yes` required) — all Parent.
- Screens (match `m-people`, `m-person-edit`, `d-people`): phone `h1` "People" with back to More; intro `p.muted` from `Summary`; `section.list[aria-label="People in the household"]` of `a.row` (large avatar in the person's colour, title, `RowSub`, food chips, chevron); `Alert Info` "Allergies show as warnings on recipes and plans. Dislikes show as a gentle note."; "Add person" primary button (parents). Desktop: toolbar `h1` + "Add person"; the `Table` with Person / Role / Portion / Allergies / Dislikes / sr-only Actions and "Edit" ghost buttons (`aria-label="Edit {name}"`), `tfoot` with the summary. Edit panel: "Edit {name}" (or "Add person"), Name (+ Age on the same row), Role `Segmented` Child/Parent with hint "Describes them and sets their usual portion. What they can change comes from their sign-in.", Portion `Segmented` ½ ¾ 1 1½ with `PortionHint`, Allergies and Dislikes text fields (hint "Separate with commas, e.g. peanuts, sesame") with the current chips above, `Alert Info` "Allergies show as warnings on recipes and plans: \"Contains peanuts — Ella is allergic.\"", "Save {name}" / Cancel. `PersonSignIn` (edit only): signed in → "Signed in as {sign_in_name}" + "Unlink sign-in"; not → "Not linked yet. Whoever signs in first with the first name {first} is linked automatically." (only while claimable), a `SelectField` "Move a sign-in here from" (people with a sign-in) + "Link"; and "Merge into…" (`SelectField` of others, confirm checkbox "{name} will be removed and their meals, absences and votes moved", danger "Merge"), "Remove {name}" (as the takeaway delete confirms). Children: the list only, no Add/Edit.
- `AppNav`: `People` (`/people`, `IconName.People`) after Takeaway places in both sidebars and both More lists; the More tab covers `/people`.

- [x] **Step 1: Unit tests** — `PeopleTextTests` (each string above, including `Summary` for 0, 1, 4 and 12 people and "3¼"), `PeopleComponentTests` (a child's render has no "Add person" and no Edit links; the row sub and chips for the sample household; the edit panel shows the sign-in section only for parents and only on edit), `AppNavTests` (People in sidebar and More for both roles; More active on `/people/x/edit`). Run to fail.
- [x] **Step 2: Implement** `PeopleText`, components, pages, endpoints, nav, CSS. PASS.
- [x] **Step 3: E2E**

```csharp
// PeopleJourneyTests
[Fact] A_parent_adds_a_person_with_an_allergy_in_the_panel();      // htmx: /people → Add person → name "Ivo{tag}", Child, ¾, allergies "peanuts" → row shows "Child, ¾ portion" and "Allergic to peanuts"
[Fact] Adding_a_person_works_without_javascript();                 // same via the full page, redirect to /people
[Fact] A_bad_portion_or_duplicate_name_shows_the_message();       // duplicate name → "Someone in the household is already called …", form values kept (both paths)
[Fact] Signing_in_claims_the_person_with_that_first_name();        // parent adds "Zed{tag}"; new context signs in as "Zed{tag} Smith" → parent's edit page shows "Signed in as Zed{tag} Smith"; Unlink → "Not linked"
[Fact] Children_see_people_but_cannot_edit();                      // "kid-…" sees the list, no Add; GET /people/new → Denied
```
Add `/people` and `/people/new` to `LayoutSweepTests` (phone and 1280).
- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "People screens: list, edit panel, sign-in link, unlink and merge"` (+ trailer).

**Notes (Task 6, as built):**
- **Correction: `Person.claimable_by_name = 13`** (output only, additive) was added. The panel must say "whoever signs in first with the first name … is linked automatically" only while that is true, and the API had no way to say so after an unlink. So `Person` now uses 1–13; phases 4–5 start at 14. `buf lint` and `buf breaking` (against a `git archive main` export) are clean. `PeopleApiTests.An_unlinked_person_is_not_claimed_by_name_again` pins it.
- Extra component `Household/PeopleView.razor` (the page body: header, `#people`, the phone "Add person" button), shared by `/people` and the edit pages, as `TakeawayPlaces` is. `PeopleList` renders `#people[data-closes-panel]`: the phone rows (`.only-phone`) and `PeopleTable` in a plain card (`.only-desktop`). `Ui/Table` gained an optional `Foot`.
- Role and Portion are radios styled as `segmented--radios` (as `DaySlotPicker` does), not the `Segmented` component, which renders submit buttons. A new person starts with neither ticked: leaving the portion unset saves the role's usual portion (`PeopleRules.DefaultPortion`); the hint says so.
- Form text is parsed by `PersonFormValues` (unit-tested): foods split on commas, semicolons or new lines; an age that is not a number is sent as -1 so the API's age message comes back.
- Save is "Save {name}" when editing and "Save person" when adding. Cancel is a link to `/people` on the no-JS page and a `method=dialog` form under htmx, outside the save form.
- Unlink and Link return to the person's panel (re-read), not the list, so the new sign-in state shows at once; Save, Merge and Remove return to the list. A refusal from any of them comes back in the panel.
- **Merge direction:** "Merge into…" on X's panel keeps the chosen person and removes X (`MergePeople(id = chosen, other_id = X)`), matching the confirmation "X will be removed and their meals, absences and votes moved". Without the confirm tick it says "Tick the box to confirm the merge.". Merge and Remove are not offered on your own person (the API refuses both).
- The desktop intro copy follows `d-people` ("…Allergies warn on any recipe or plan that contains them; dislikes are a gentle note."); the phone intro is "Who's eating sets how much we cook. " + `Summary`. Desktop's highlighted row (`table__row--selected`, `aria-current`) is the one being edited on the no-JS page.
- E2E: `A_bad_portion_or_duplicate_name_shows_the_message` runs both paths (theory) and changes a radio's value to 0.6 in the page so the server is the gate tested. The People e2e tests were written after the screens, so they were not seen failing first.
- Verdicts (commit `623f6a6`): `scripts/test.sh unit` launch `1263380731999900958`, `scripts/test.sh integration` launch `1859566445780556730`, `scripts/test.sh e2e` launch `4365421093179858013`, all `meridian.git.sut-sha` `623f6a6981ff52e7e539dc8159d89cde5c24318001424477f1d1f7d66031f0ad`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings.

---

### Task 7: Who's home: the mark-out sheet, the day sheet, tiles and the board

**Files:**
- Create: `Web/HomeText.cs`; `Web/Components/Plan/WhosHome.razor`, `Plan/MarkOutPanel.razor`; `Web/Components/Pages/PlanOut.razor` (`/plan/{Week}/out`)
- Modify: `Web/PlanModel.cs` (`PlanModel.People`, `PlanModel.Absences`, `PlanLoader` loads `ListPeopleAsync` + `ListAbsencesAsync(week)`; `DayPanelModel` exposes them), `Web/WebEndpoints.cs`, `Plan/DayPanel.razor`, `Plan/MealTile.razor` (+ the empty-day tile), `Plan/PlanBoard.razor`/`BoardCard.razor`, `wwwroot/css/mise.css`
- Test: `tests/Mise.UnitTests/Web/HomeTextTests.cs`, `Ui/PlanComponentTests.cs`; `tests/Mise.EndToEndTests/WhosHomeJourneyTests.cs`, `LayoutSweepTests.cs`

**Interfaces:**
- `public static class HomeText`:
  - `string? HomeLine(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date, MealSlot slot)` → null when nobody is out; one person with a note → "3 of 4 home · Ella at Nan's" (the name, a space, then the note with its first letter lower-cased: "At Nan's" → "at Nan's"); one person without a note → "3 of 4 home · Ella's out"; two or more → "2 of 4 home · Ella and Sam are out".
  - `string BoardOut(Absence a)` → "Ella out, at Nan's" / "Ella out".
  - `string PortionsLine(IReadOnlyList<Person> home)` → "Mum, Dad and Sam: 2½ portions, rounded up to 3." (whole sums: "…: 3 portions.").
  - `string OtherSlotsHint(...)` → "Breakfast and lunch: everyone's home." / "Breakfast: Sam's out." (one line naming who's out per other slot, or everyone home).
  - `string MarkOutButton(IReadOnlyList<string> names, IReadOnlyList<MealSlot> slots)` → "Mark Ella out for dinner", "Mark Ella and Sam out for lunch and dinner", none → "Everyone's home".
- Routes (all Member; the API enforces the child rule): `GET /plan/{week}/out?date=&slot=` (page: plan behind, panel open), `GET /plan/{week}/_out?date=&slot=` (fragment; also re-rendered on change under htmx with the posted state), `POST /plan/{week}/out` (form `Date`, `Slots[]` (1–3), `Out[]` person ids, `Note`): for each person the caller may change and each chosen slot, `Out` → `SetAbsence` (with the note), else `ClearAbsence`; success → plan (or `PlanBody` under htmx); `ApiForbiddenException` → Denied. `POST /plan/absences/toggle` (form `Person`, `Date`, `Slot`, `Week`): flips one absence; back to the day sheet (or the day panel fragment under htmx).
- Mark-out sheet (`m-mark-out`): title "Who's out?" + long date; `section.list` "Turn on anyone who won't be home" with a row per person (avatar, name, "Home · portion 1" / "Out · portion ¾") and a switch that is a real checkbox (`name=Out value=id`; use `Ui/Switch` if it renders an input, else give it a checkbox mode); rows a child may not change are disabled; "Where are they?" field with hint "Optional. Shows on the plan so everyone knows."; "Out for" checkboxes Breakfast/Lunch/Dinner (the opened slot ticked); `Alert Info` "{Day} dinner: {n} home, so it serves {s} and the shopping list buys for {s}. If a meal is already planned, its servings change too."; primary button from `MarkOutButton`.
- Day sheet (`m-day-whos-home`): `WhosHome` section "Who's home for dinner" + "{h} of {n}", one form per person posting the toggle (`.person-toggle.person-toggle--home`, `aria-pressed` true = home; out: dashed, struck-through name, "Out, at Nan's"; `aria-label` "Ella, out for dinner at Nan's. Mark home" / "Mum, home for dinner. Mark out"), `OtherSlotsHint`, and a "Who's out…" link to the mark-out sheet. An empty dinner card reads "Nothing planned yet", meta "{h} home · serves {s}" and "Shopping counts {s}", then `PortionsLine`.
- Tiles: the empty-day sub becomes `HomeLine` when someone's out; a planned dinner's detail line gains " · {h} of {n} home" when someone's out.
- Board (`d-plan-whos-home`): when someone's out for a cell's slot, the cell shows a link to the mark-out sheet (`aria-label` "Who's home Friday dinner: 3 of 4. Ella is out, at Nan's. Change") with a small `avatar-stack` (out last, `.avatar--out`) and `board__sub` "<b>3 of 4 home</b><br>Ella out, at Nan's".
- CSS: `.avatar--sm` (24 px), `.avatar--out` (faded), `.person-toggle--home` (tall tile; `[aria-pressed=false]` dashed border, muted, struck-through name).

- [x] **Step 1: Unit tests** — `HomeTextTests` for each string above (sample household; Ella out at Nan's Friday dinner); `PlanComponentTests`: the day panel renders "3 of 4" and a disabled toggle for others when the viewer is a child (`MyPersonId` from `is_me`); the mark-out panel ticks the opened slot and labels the button; the empty tile shows "3 of 4 home · Ella at Nan's". Run to fail.
- [x] **Step 2: Implement** model loading, `HomeText`, components, endpoints, CSS. PASS.
- [x] **Step 3: E2E**

```csharp
// WhosHomeJourneyTests (person "Ivo{tag}" created through the API helper or People page; a FreshWeek-style far-future Friday)
[Fact] A_parent_marks_someone_out_for_dinner_in_the_sheet();   // htmx: plan → Friday tile → day sheet → "Who's out…" → switch Ivo{tag}, note "At Nan's" → tile sub matches /\d+ of \d+ home · Ivo{tag} at Nan's/
[Fact] Marking_out_works_without_javascript();                 // same through /plan/{week}/out, redirect to the plan
[Fact] The_day_sheet_toggle_marks_them_home_again();           // press "Ivo{tag}, out for dinner at Nan's. Mark home" → tile no longer names Ivo{tag} (both paths)
[Fact] A_child_can_only_mark_themselves_out();                 // "kid-{tag}" marks self out → their name on the tile; others' toggles disabled; a crafted POST for Ivo{tag} → Denied
[Fact] The_board_shows_who_is_out();                           // 1280: the Friday dinner cell link "Who's home Friday dinner: …Ivo{tag} is out…"
```
Add the mark-out page to `LayoutSweepTests`.
- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Who's home: mark-out sheet, day sheet toggles, tiles and board"` (+ trailer).

**Notes (Task 7, as built):**
- **Copy from the render over the plan:** the day sheet's link to the mark-out sheet reads "Mark someone out" (`m-day-whos-home`), not "Who's out…". The e2e tests press that.
- `MarkOutModel` / `MarkOutPanels` (`Web/MarkOutModel.cs`) hold the sheet's state: `Start` (who's out for the opened meal now, that meal ticked, their note) or `Posted` (what the form holds; people the caller can't change keep their stored state, as their disabled switches show). `Ui/Switch` gained a checkbox mode (`FieldName`, `Value`): `input.switch[role=switch]` inside `label.switch-tap`.
- Under htmx, a switch or meal tick re-renders the sheet body from the form (`GET /plan/{week}/_out?posted=true&…`, `hx-trigger="change[target.type==='checkbox']"`), so the rows, summary and button follow. A refused post comes back into the sheet (`HX-Retarget #panel-host`) or, without JS, to `/plan/{week}/out?…&error=` with the choices kept. No meal ticked → "Choose at least one meal they'll be out for.".
- `POST /plan/{week}/out` reads the day's absences first and only calls the API for changes (set when newly out or the note differs, clear when back in), since the e2e household holds every test sign-in. One note applies to everyone marked out. Ids posted for people the caller can't change are sent first, so the API's PERMISSION_DENIED (→ `/denied`) comes before anything is stored.
- The toggle (`POST /plan/absences/toggle`) returns `DayPanelUpdate` under htmx: the day sheet for `#panel-host` plus `PlanBody` with `hx-swap-oob` (new `PlanBody.Oob`), so the tile behind updates too. Without JS it redirects to the day page; `PlanDay` now reads `?error=` into `DayPanelModel.Error`.
- An empty week where someone is out shows its seven tiles (not "Nothing planned yet"), so an absence shows on the day before anything is planned (spec). A parent's empty tile opens the day sheet (not the add sheet) when someone's out, as the render links it. The day sheet's subtitle with nothing planned is "December · nothing planned yet".
- `HomeText` also has `Away`, `Home`, `Count`, `ToggleLabel`, `ToggleSub`, `RowSub`, `ServesAlert` ("Friday lunch: nobody's home, so nothing is bought for it." when everyone's out), `BoardLabel`, `JoinAnd`. The board stacks at most 6 faces (out last, at most 3 of them) and names every absence in `board__sub`.
- `PlanLoader` sets `MyName` to the caller's person's name when they have one, so "(your vote)" still matches after a rename (the Task 2 note).
- Verdicts (commit `b2338ef`): `scripts/test.sh unit` launch `1250536735672474581`, `scripts/test.sh e2e` launch `3500311893438331708`, both `meridian.git.sut-sha` `b2338ef659c7839b1ee6da18cb663b6709087baed50cebcc776152bc7b6a4dc9`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings; no proto changes. Integration not run (no API change).

---

### Task 8: Who's eating: the add sheet, the eaters panel and stacked meals

**Files:**
- Create: `Web/EatersText.cs`; `Web/Components/Ui/PersonCheck.razor`; `Web/Components/Plan/EatersPanel.razor`, `Plan/EatersLine.razor`; `Web/Components/Pages/PlanEaters.razor` (`/plan/entries/{Id}/eaters`)
- Modify: `Web/PlanView.cs` (`AddMealRequest`/`AddMealModel`: `Eaters`, `EatersDefault`), `Plan/AddMealPanel.razor`, `Web/WebEndpoints.cs` (`AddEntryForm` + eaters endpoints), `Plan/DayPanel.razor`, `Plan/MealTile.razor`, `Plan/TonightCard.razor`, `Plan/BoardCard.razor`, `Web/MealText.cs`, `wwwroot/css/mise.css`
- Test: `tests/Mise.UnitTests/Web/EatersTextTests.cs`, `Ui/AddMealPanelTests.cs`, `Ui/PlanComponentTests.cs`, `Ui/UiControlComponentTests.cs`; `tests/Mise.EndToEndTests/EatersJourneyTests.cs`

**Interfaces:**
- `PersonCheck.razor`: `<label class="person-toggle">` wrapping a visually hidden checkbox (`name`, `value`, `checked`, `disabled`), the large avatar and name, optional sub. CSS: `.person-toggle:has(input:checked)` looks like `[aria-pressed=true]`; `:has(input:focus-visible)` shows the outline.
- `public static class EatersText { public static string Line(IReadOnlyList<Person> eating, IReadOnlyList<Person> home); public static string StackLine(string title, IReadOnlyList<Person> eating); }` → "Everyone's eating" (eating == home), "Mum, Dad and Sam", "Nobody's home"; stack "Pasta · Ella, Sam".
- `MealText.Detail`: freezer with `servings < servings_needed` → "Freezer · {servings} portions for {needed}" (1 → "1 portion for 3"); `servings == 0` with people → "{Kind} · nobody's home".
- Add sheet (`m-add-cook`, `d-add`): a "Who's eating" field (`role=group`, label "Who's eating") of `PersonCheck`s after the choice, for planned and vote modes. Defaults ticked = home for that date and slot minus people named on other planned meals there (for a second meal in a slot that leaves only the rest). Hidden `EatersDefault` (comma ids). Under htmx, changing a tick re-renders the panel body (as the kind picker does) so the servings placeholder follows ("Leave blank for {n}: {PortionsLine}"). The endpoint sends empty `eater_ids` when the posted set equals `EatersDefault`, else the posted set; blank Servings → 0.
- Eaters panel: `GET /plan/entries/{id}/eaters?week=` (page) and `/plan/entries/_eaters?id=&week=` (fragment), Parent. Title "Who's eating {title}?", `PersonCheck`s (ticked = `eating_ids`, out people disabled with "Out"), Servings stepper (value only when `servings_fixed`; hint "Leave blank to work it out from who's eating"), "Save". `POST /plan/entries/{id}/eaters` (form `Eaters[]`, `EatersDefault`, `Servings`, `Week`) → `SetMealEntryEatersAsync`; refusal re-renders with the message (htmx) or redirects back with `error` (no JS).
- Day sheet entries (`m-day`): `EatersLine` = small `avatar-stack` + `EatersText.Line` + "Change" link to the eaters panel (parents). Tiles, Tonight card and board cards: when a slot has more than one planned meal, each line uses `StackLine`.

- [x] **Step 1: Unit tests** — `EatersTextTests`; `MealText` freezer-short and nobody lines; `AddMealPanelTests`: `Who_is_eating_ticks_everyone_home_by_default`, `A_second_meal_in_a_slot_ticks_only_the_rest`, `People_out_are_not_ticked`; `PlanComponentTests`: stack lines "Pasta · Ella, Sam / Curry · Mum, Dad"; `UiControlComponentTests`: `PersonCheck` renders a checked checkbox inside `label.person-toggle`. Run to fail.
- [x] **Step 2: Implement.** PASS.
- [x] **Step 3: E2E**

```csharp
// EatersJourneyTests (people "Ivo{tag}", "Una{tag}" via the API; far-future Friday)
[Fact] Two_dinners_split_who_is_eating();               // htmx: plan "Curry {tag}" (defaults); add "Pasta {tag}" for Friday ticking only Una{tag} → tile stack has "Pasta {tag} · Una{tag}" and Curry no longer lists Una{tag}
[Fact] Splitting_dinners_works_without_javascript();    // same through /plan/{week}/add posts
[Fact] Changing_who_is_eating_updates_the_servings();   // day sheet → Change → untick all but Ivo{tag} → Save → tile "Recipe · serves 1"; typed 6 → "serves 6" (both paths)
```
- [x] **Step 4: Build, verdicts, commit.** `scripts/test.sh unit`, `scripts/test.sh e2e`. `git commit -m "Who's eating in the add sheet and day sheet; stacked meals name their eaters"` (+ trailer).

**Notes (Task 8, as built):**
- The defaults live in a pure `Eaters` class beside `EatersText` (`Web/EatersText.cs`): `Defaults` (everyone home minus the explicit `eater_ids` of the *other* planned meals in the slot, the API's rule), `Of` (an entry's `eating_ids` as people, household order), `ToSend` (posted set equal to `eatersDefault` → empty `eater_ids`, else the posted set) and `NoneTicked`. Unticking everyone when the default has people is refused with "Tick who's eating." (otherwise it would send an empty list, which means "everyone else").
- `EatersText` also has `Title(entry, mealsInSlot, people)`: tiles, the Tonight card and board cards use `StackLine` only when the slot has several planned meals **and** the household has people (without people the old plain titles stay). An empty stack reads "Curry · nobody". `Line` with nobody eating but people home reads "Nobody's eating".
- `MealText.Detail(entry, people = 0)`: "{Kind} · nobody's home" needs the household size, since an entry's `servings` of 0 is otherwise ambiguous (old test entries, an empty household).
- Add sheet: "Who's eating" shows for every kind once a day is chosen and there are people (`AddMealModel.WithEaters`, `People`, `Absences`, `Eaters`, `EatersDefault`, `ShowsEaters`, `BlankServings`, `ServingsHint`). Out people render unticked and disabled ("Out"). The group re-renders `.panel-body` with `hx-get="/plan/{week}/_add" hx-include="closest form" hx-params="not __RequestVerificationToken" hx-sync="this:replace"`; a hidden `eatersPosted=true` tells "nobody ticked" from "use the defaults". `AddMealQuery.Servings`/`ExtraToFreeze` are text (a blank number box sends `servings=`, which an `int?` query parameter refuses with a 400). With people, leftovers no longer pre-fill 4 servings, and the recipe rows drop `data-servings` (panel.js no longer overwrites the worked-out placeholder; its leftovers alert falls back to the placeholder). Hints: "Leave blank for 4: Mum, Dad, Ella and Sam: 3¼ portions, rounded up to 4." / "Tick who's eating.".
- Eaters panel (`EatersModel` in `Web/EatersModel.cs`, `Plan/EatersPanel.razor`, `Pages/PlanEaters.razor`): `eatersDefault` is computed with the meal itself left out, so saving an untouched panel keeps a defaulted meal following who's home. People named on the meal who are out are kept as hidden `eaters` fields, so saving doesn't drop them for good. Success goes through `PlanActionAsync` (plan, or `PlanBody` under htmx); a refusal comes back into the panel (`HX-Retarget #panel-host`) or, without JS, to the page with `?error=`. `PlanLinks.Eaters`/`EatersFragment`.
- `PersonCheck` is `label.person-toggle.person-check` (CSS `:has(input:checked)`, `:has(input:focus-visible)`, `:has(input:disabled)` dashed); `.eaters__people` grid, `.eaters-line`.
- E2E: the plan's `Two_dinners_split_who_is_eating` and `Splitting_dinners_works_without_javascript` are one `[Theory]` (`javaScript` true/false), as is `Changing_who_is_eating_updates_the_servings`. The e2e household holds every sign-in, so the tests untick everyone but the one person by name.
- Verdicts (commit `dbe74f5`): `scripts/test.sh unit` launch `2436293333796134055`, `scripts/test.sh e2e` launch `4571867702971201745`, both `meridian.git.sut-sha` `dbe74f5a5293f47d45ab36a27c49d40cbbefeab90df402920a28b0f6dda72472`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings; no proto changes. Integration not run (no API change).

---

### Task 9: Allergy warnings on screen, and finishing the phase

**Files:**
- Create: `Web/WarningText.cs`; `Web/Components/Plan/FoodAlerts.razor`
- Modify: `Web/Components/Pages/RecipeView.razor` (+ who's eating card), `Plan/AddMealPanel.razor` (recipe rows), `Plan/TonightCard.razor`, `Plan/DayPanel.razor`, `Plan/MealTile.razor`, `Plan/BoardCard.razor`, `wwwroot/css/mise.css`, `CLAUDE.md` (Architecture: one **People** bullet), this plan (self-review notes)
- Test: `tests/Mise.UnitTests/Web/WarningTextTests.cs`, `Ui/PlanComponentTests.cs`; `tests/Mise.EndToEndTests/AllergyJourneyTests.cs`, `LayoutSweepTests.cs`

**Interfaces:**
- `public static class WarningText { public static IReadOnlyList<string> Headlines(IEnumerable<FoodWarning> w); public static string Detail(FoodWarning w); public static IReadOnlyList<string> DislikeNotes(IEnumerable<FoodWarning> w); public static string Chip(FoodWarning w); }`:
  - Allergies grouped by food: "Contains peanuts — Ella is allergic", "Contains peanuts — Ella and Sam are allergic", "… — Ella, Sam and Mum are allergic".
  - `Detail`: "Peanut butter and crushed peanuts are in this recipe." / "Peanut butter is in this recipe." (first letter capitalised; three or more joined "a, b and c").
  - Dislikes grouped by person: "Sam doesn't like mushrooms", "Sam doesn't like mushrooms or olives".
  - `Chip`: the food capitalised ("Peanuts"); in the add sheet "Peanuts · Ella".
- Recipe page (`m-recipe-allergy`): under the title, `Alert Error role=alert` per headline (`<strong>` headline + `t-small` detail), then dislike notes as `p.t-small.muted`; a "Who's eating" `Card` with one `PersonToggle` per person inside a GET form to `/recipes/{id}` (each button submits `eaters` = the set with that person toggled, comma-separated; `aria-label` "Ella is eating, allergic to peanuts"; `Alert` on allergic eaters), then "Serves {n}" + "From {3¼} portions" (the stepper/`servings` query still overrides). Ingredients that matched get a `chip chip--danger` (allergy) or `chip` (dislike) with `Chip`. No `eaters` query → everyone. Warnings come from `ListFoodWarningsAsync([id], eaters)`.
- Add sheet: each recipe row that conflicts with the ticked eaters gets a danger chip "Peanuts · Ella" (one `ListFoodWarningsAsync` call for the rows shown).
- Plan: `FoodAlerts` (the headlines and dislike notes for an entry's `warnings`) on the Tonight card and each day-sheet entry; tiles get a `Warning` icon with sr-only text = the first headline; board cards a small `chip chip--danger` with the food. Nothing is disabled by a warning.

- [x] **Step 1: Unit tests** — `WarningTextTests` (each string above); `PlanComponentTests`: a tile with an allergy warning has the icon and sr text, the day panel shows the alert, a dislike renders muted, and the plan buttons are still enabled. Run to fail.
- [x] **Step 2: Implement.** PASS.
- [x] **Step 3: E2E**

```csharp
// AllergyJourneyTests (person "Ivo{tag}" allergic to "zorbnuts{tag}"; recipe "Satay {tag}" with "3 tbsp zorbnut{tag} butter")
[Fact] The_recipe_warns_who_is_allergic();               // /recipes/{id} → alert "Contains zorbnuts{tag} — Ivo{tag} is allergic"; the ingredient has the chip
[Fact] Untoggling_the_person_clears_the_warning();       // press "Ivo{tag} is eating, allergic to …" (GET form; also with JS off) → no alert for Ivo{tag}
[Fact] The_plan_warns_but_still_plans();                 // add sheet shows "Zorbnuts{tag} · Ivo{tag}" on the row; Plan works; day sheet shows the alert; mark Ivo{tag} out → alert gone
```
Add a recipe page with warnings to `LayoutSweepTests`.
- [x] **Step 4: Phase sweep.** Add the CLAUDE.md **People** bullet (`PeopleService` in `mise.household.v1`; claimed at sign-in by first name; absences; empty eaters = everyone home not on another meal; servings on read unless overridden; freezer portions follow; warnings never block). Fill in "Self-review notes" below with what was built and any deferrals. `buf lint`, `buf breaking`.
- [x] **Step 5: Build, verdicts, commit.** `scripts/test.sh all`; record the three launches. `git commit -m "Allergy and dislike warnings on recipes, the add sheet and the plan"` (+ trailer).

**Notes (Task 9, as built):**
- `WarningText` also has `AllergyGroups` (allergies by food, case ignored, first warned first), `Headline(food, group)`, `RowChips` (the add sheet's "Peanuts · Ella", grouped: "Peanuts · Ella and Sam"), `IngredientChips(name, warnings)`, `EaterLabel` ("Ella is eating, allergic to peanuts" / "Mum isn't eating") and `IsAllergic`. Foods read inside a sentence lose only their first capital.
- The recipe page's who's eating card is its own component, `Partials/RecipeEaters.razor`, unit-tested in `Ui/RecipeWarningComponentTests`. The query is parsed by `Web/RecipeEatersQuery.cs`: absent → everyone, `eaters=none` (or empty) → nobody, unknown ids dropped. Nobody ticked reads "Nobody's eating" and the ingredients scale for the recipe's own servings. The page asks `ListFoodWarnings` for everyone (not just the eaters) so a toggle can say "Ella isn't eating, allergic to peanuts"; the alerts and ingredient chips keep only the eaters'. The existing "Serves / Scale" box stays as the override (the render's stepper) and carries `eaters` as a hidden field; `/recipes/{id}/_ingredients` takes `eaters` so the htmx re-render keeps the chips. The toggles are a plain GET form with JS on too (a full page load).
- Add sheet: `AddMealModel.Warnings` + `RowChips(choice)`; `LoadAsync` makes one `ListFoodWarningsAsync` call (rows shown, ≤ 200; the ticked eaters) for the Cook kind only. Rows stay pickable.
- Plan: `FoodAlerts` on the Tonight card (all of tonight's dinners) and each day-sheet planned entry; tiles get `.tile__warn` (Warning icon + sr-only first headline across the day's dinners); board cards a `chip chip--danger` per allergen with the headline as `title`. Dislikes only show in `FoodAlerts`.
- `LayoutSweepTests` gained `/recipes/{warned}` (a child allergic to a long food name). It caught the page scrolling sideways at 320 px: matched chips and alert text now wrap (`.ing__name`, `.ing__warn`, `.food-alert`).
- E2E `Untoggling_the_person_clears_the_warning` is a `[Theory]` (JS on/off) and also checks Scale keeps who's eating. The e2e tests were written after the screens, so they were not seen failing first; the unit tests were (they did not compile).
- No proto changes. `buf lint` clean; `buf breaking` against a `git archive main` export clean.
- Verdicts (commit `9ca3757`): `scripts/test.sh all`: unit launch `2132326211872970553`, integration launch `1676071870727487006`, e2e launch `1384990321174278658`, all `meridian.git.sut-sha` `9ca3757216a357c75c1e4a33a5bc1f8255bbf8ce6717ee640990654bd6cf6ee9`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified. `dotnet build Mise.slnx` 0 warnings.

---

## Self-review notes

- **Spec coverage (phase 3 slice):** `PeopleService` with name, colour, portion, allergies, dislikes and role (Task 1); OIDC `sub` claimed automatically by first name, else created, with unlink / re-link / merge (Tasks 1, 6); `SetAbsence`/`ClearAbsence` with the child-self rule (Task 2); `eater_ids` with defaults from who's home and several meals per slot (Tasks 3, 8); servings on read unless `servings_override` (Task 3); freezer portions re-adjusted on eater change (Task 4); votes linked to people where the subject is linked (Task 2, Call 10); allergy/dislike warnings, never blocking, on recipe, add sheet and plan (Tasks 5, 9); People screens (Task 6); the mark-out sheet, who's home on the day sheet, tiles and board (Task 7).
- **Deferred by design:** "Start cooking" and step timing rules (phase 4), cook sessions and live updates (phase 5), the BlazingStory catalogue (phase 6). `MealEntry` 31+ and `Person` 13+ are free for them.
- **Names used across tasks:** `PeopleRules`, `PersonClaims.{Read, PickToClaim, NewName, FirstWord}`, `SignIn`, `ClaimablePerson`, `PersonDirectory.EnsureCallerAsync`, `ClaimOnSignIn.HandleAsync`, `RpcErrors.PermissionDenied`, `WhoIsEating.{Resolve, ServingsFor}`, `Diner`, `SlotMeal`, `Eating`, `MealServings.{ResolveAsync, ReconcileFreezerAsync, ReconcileFreezerFromTodayAsync}`, `FreezerPortions.Adjust`, `FoodWarnings.{Find, AllergyMatches, DislikeMatches}`, `PersonFoods`, `PeopleText`, `HomeText`, `EatersText`, `WarningText`, `PersonCheck`, `WhosHome`, `MarkOutPanel`, `EatersPanel`, `EatersLine`, `FoodAlerts`. Client: `ListPeopleAsync`, `GetPersonAsync`, `CreatePersonAsync`, `UpdatePersonAsync`, `DeletePersonAsync`, `ClaimMyPersonAsync`, `UnlinkPersonAsync`, `LinkPersonAsync`, `MergePeopleAsync`, `SetAbsenceAsync`, `ClearAbsenceAsync`, `ListAbsencesAsync`, `SetMealEntryEatersAsync`, `ListFoodWarningsAsync`.
- **Routes:** `/people`, `/people/new`, `/people/{id}/edit`, `/people/_edit`, `/people/save`, `/people/{id}/{delete|unlink|link|merge}`; `/plan/{week}/out` + `_out` (GET), `/plan/{week}/out` (POST); `/plan/absences/toggle`; `/plan/entries/{id}/eaters` + `/plan/entries/_eaters` (GET), `/plan/entries/{id}/eaters` (POST). API: `/v1/people`, `/v1/people/{id}`, `/v1/people:claim`, `/v1/people/{id}:{unlink|link|merge}`, `/v1/absences`, `/v1/absences:clear`, `/v1/food-warnings`, `/v1/meal-entries/{id}:eaters`.
- **As built (phase sweep, Task 9):** every task landed; corrections are in each task's notes: `FoodWarning` lives in `mise.plans.v1` (buf package cycle), `Person.claimable_by_name = 13` (so phases 4–5 start `Person` at 14; `MealEntry` 31+ still free), the day sheet link reads "Mark someone out", allergy test foods carry the tag in front. Extra names: `PeopleView`, `PersonFormValues`, `MarkOutModel`/`MarkOutPanels`, `EatersModel`, `Eaters`, `RecipeEaters`, `RecipeEatersQuery`.
- **Deferred:** the recipe page's who's eating card is a GET form (no htmx swap); the render's in-card stepper is the existing Scale box. Every phase 3 Meridian run ended **NO VERDICT** (no `mise` Meridian project for the key): the phase is unverified until that project exists and the tiers are re-run.
- **Review fix (commit `8d07f90`):** with nobody in the household, a freezer meal planned or chosen took 0 portions (it fell back to `PortionsTaken`, still 0 before it took any). `MealServings.ResolveAsync` now falls back to up to 4 of what's left unless it already holds portions. Test: `EmptyHouseholdApiTests` (its own fixture and database, so the household is really empty), red before the fix. Verdicts: `scripts/test.sh unit` launch `2291392541212316316`, `scripts/test.sh integration` launch `2854775567718525078`, both `meridian.git.sut-sha` `8d07f9035740e28ff29a73478c3df23254501f48fe258b5c00d0f95d31bb0215`, each **RESULT: NO VERDICT** (unattributed: no `mise` Meridian project for the key). Unverified.
