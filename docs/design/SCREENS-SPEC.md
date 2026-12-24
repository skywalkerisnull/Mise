# Mise screens: build spec (read all of it before writing anything)

Mise is a family kitchen app (recipes, weekly meal plan with kids' votes, freezer, pantry/garden, shopping list
pushed to Coles, roast timers). The look is "Fridge door": Rubik type, navy ink, sunflower / peach / sky / violet
meal-kind colours, light and dark. You are rendering static mockup screens ("artboards") for a design canvas.

## Non-negotiables

1. **Use only the shared stylesheet** `/home/ubuntu/.cache/claude-code-tmp/claude-1000/s/927768387862/scratchpad/mise-ds/mise.css`
   (read it first; it is the design system). Use its classes and CSS variables. No raw hex colours in artboards.
   Inline `style` only for layout glue (flex/grid/gap/padding/width/margins) and `var(--token)` references.
   If you truly need a component the CSS lacks, build it from tokens with inline styles AND list it under
   "CSS gaps" in your report.
2. Theme: root element `<div class="mise m-screen" data-theme="light">` (phone) or
   `<div class="mise d-app" data-theme="light">` (desktop). Dark = `data-theme="dark"`, same markup.
3. Meal kind = class on the element that holds `.mag`/`.dayblock`/`.chip--kind`: `k-recipe`, `k-freezer`,
   `k-leftovers`, `k-takeaway`. Votes use `.tile--vote` / `.dayblock--vote` / `.chip--outline`.
   Every kind shows colour + icon + word (never colour alone).
4. Icons: only the inline SVGs in the Icon set below (stroke, `currentColor`, `aria-hidden="true"`); icon-only
   buttons get `aria-label`. No emoji.
5. Accessibility as drawn: real `<button>`, `<a href>`, `<input>` + `<label>`; touch targets ≥ 44 px on phone.
6. Copy: plain, sentence case, active verbs, Australian English ("colour", "favourite"). Buttons say what happens
   ("Plan Rosso's for Friday", "Start cooking"). No lorem ipsum, no invented stats. Use the sample data below
   so all screens agree.
7. No all-caps labels, no "·"-joined decoration beyond the meta lines already used ("Recipe · serves 6"),
   no gradients, no left-border cards, no emoji.
8. Phone vs desktop are different designs, not stretched copies (see Platform rules).

## Artboard file format (Design canvas `.dc.html`)

Format reference: `/home/ubuntu/.cache/claude-code-tmp/claude-1000/s/927768387862/scratchpad/type.txt` lines 1–208
(syntax card) and 274–326 (skeleton + "Rules that bite"). Template — copy exactly, change title, root and content:

```html
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Plan, phone, light</title>
<script src="./support.js"></script>
<link rel="stylesheet" href="/_blob/ceb64dcb26fcf12dba790ee05c733c3a">
</head>
<body>
<x-dc>
<helmet>
<link rel="preconnect" href="https://fonts.googleapis.com">
<link href="https://fonts.googleapis.com/css2?family=Rubik:wght@400;500;700;800&amp;display=swap" rel="stylesheet">
<style>
body{margin:0}
</style>
</helmet>
<div class="mise m-screen" data-theme="light">
  ...
</div>
</x-dc>
<script type="text/x-dc" data-dc-script data-props='{"$preview":{"width":390,"height":844}}'>
class Component extends DCLogic {
  renderVals() { return {}; }
}
</script>
</body>
</html>
```

Rules: close every non-void element, quote every attribute, `&amp;` in URLs, no `innerHTML`/scripts building UI,
no iframes, no network except the two links above. Keep each file lean (≈ 8–14 KB). Set `$preview` height to the
real content height (phone min 844; desktop 900, taller if the page scrolls). Static mockups: `renderVals` returns
`{}`. File names: `[a-z0-9-]+.dc.html`, all in ONE flat folder
`/home/ubuntu/.cache/claude-code-tmp/claude-1000/s/927768387862/scratchpad/mise-screens/project/`.
Prefix `m-` phone, `d-` desktop, `flow-` storyboards. Dark variants end `-dark`.

## Platform rules

**Phone (390 wide)**: `.m-header` (wordmark left; right: page actions, avatar of the signed-in person) +
`.m-content` + bottom `.tabbar` with 5 tabs: Plan, Recipes, Cook, Shopping, More (icons: calendar, book, flame,
cart, menu). The tabbar is on every top-level screen, hidden in cook mode and inside sheets. Secondary screens
(Pantry, Freezer, Takeaway places, People, Roast guides, Settings) live under More and get a back button
(chevron-left `.btn-icon`) in the header. Adding/editing happens in bottom `.sheet`s over a `.scrim`. One primary
action per screen, at thumb height.

**Desktop (1440 × 900)**: `.d-app` = `.sidebar` (wordmark, `.nav` with icons: Plan, Recipes, What can we make,
Cook, Shopping (count 23), Pantry, Freezer, Takeaway places, People, Roast guides; bottom: theme `.segmented`
Auto/Light/Dark and "Mum · Sign out") + `.d-main` (toolbar: `.t-h1` title + actions) + optional `.d-aside`
(contextual panel). Desktop uses density: tables/grids, multi-column, side-by-side detail, drag and drop with a
visible click alternative, hover-free (never rely on hover). Editing opens a right `.drawer` over `.scrim`, or
inline in the page. Keyboard: show a focus ring on one control per screen where natural.

## Sample data (use exactly)

- Today: **Saturday 19 December 2026**, Brisbane. Week **Sat 19 – Fri 25 December** (weeks run Saturday–Friday).
- Household (People): **Mum** (parent, avatar `pa`, portion 1), **Dad** (parent, `pb`, 1), **Ella** (child, 9,
  `pc`, portion ¾, **allergic: peanuts**), **Sam** (child, 6, `pd`, portion ½, **dislikes: mushrooms**).
  Everyone = 4 people, 3¼ portions → recipes round up to serves 4 unless changed.
  Signed in as Mum (parent) unless the screen is the child view (then Ella).
- Week plan (dinners): Sat 19 **Pizza from Rosso's** (takeaway, note "Two large, one garlic bread", Ella and Sam
  voted); Sun 20 **Rolled rib eye roast** (recipe, serves 6 + 4 for Monday, roast guide "Beef, rolled rib eye",
  breakfast **Pancakes**); Mon 21 **Rib eye rolls** (leftovers from Sunday); Tue 22 **Spaghetti bolognese**
  (recipe, serves 5, cook 4 extra to freeze; lunch **Zucchini slice**); Wed 23 **Beef and barley soup** (freezer,
  frozen 3 October, 5 portions left); Thu 24 vote: **Chicken tacos** (Ella, Sam) vs **Zucchini fritters** (Mum);
  Fri 25 empty.
- Freezer: Beef and barley soup (5 left, frozen 3 Oct), Chicken korma (3 left, frozen 14 Aug — over 3 months,
  flagged "4 months old"), Bolognese sauce (4 left in 2 containers of 2,
  part: "Just the ragu, no pasta", frozen 2 Dec), Pumpkin soup (2 left, 20 Nov).
- Pantry: pantry — rice, pasta, plain flour, olive oil, tinned tomatoes; fridge — eggs, milk, parmesan, butter;
  garden — zucchini (in season), basil (in season), lemons (in season), tomatoes (not in season).
- Takeaway places: **Rosso's Pizza** (ordered 6 times, menu link), **Thai Orchid** (4 times), **Fish and chips at
  the jetty** (twice).
- Shopping list for the week: 23 to buy, 6 already have (auto-ticked: olive oil, parmesan, eggs, basil, zucchini,
  plain flour). Sample lines: 2.6 kg beef rolled rib eye; 750 g beef mince; 2 brown onions; 3 carrots; 2 celery
  sticks; 700 g passata; 500 g spaghetti; 1 kg potatoes; 1 bunch rosemary; 12 bread rolls; 8 corn tortillas;
  500 g chicken thigh; 1 iceberg lettuce; 200 g sour cream; 2 limes. "Send to Coles" button (parents).
- Recipes (library of 64 imported from the family blog plus own): Rolled rib eye roast, Spaghetti bolognese,
  Zucchini fritters, Zucchini slice, Chicken tacos, Pancakes, Basil pesto, Beef and barley soup, Lemon
  delicious pudding, Chicken korma. Tags: dinner, kids love, freezer friendly, quick, vegetarian.
- Bolognese recipe: serves 4 (base), 1 h 20 min, tags dinner / freezer friendly / kids love. Ingredients at
  serves 4: 500 g beef mince, 1 brown onion, 2 carrots, 2 celery sticks, 2 garlic cloves, 2 tbsp olive oil,
  700 g passata, 1 tbsp tomato paste, 1 cup beef stock, 400 g spaghetti, parmesan to serve. 9 steps:
  1 Dice the onion, carrots and celery. 2 Crush the garlic. 3 Heat the oil and soften the vegetables (8 min).
  4 Add the mince and cook until browned, breaking it up (8 min). 5 Stir in tomato paste, passata and stock.
  6 Simmer, lid ajar, stirring now and then (45 min). 7 Cook the spaghetti (10 min). 8 Grate the parmesan.
  9 Serve the sauce over the spaghetti.
- Roast: Rolled rib eye, 2.6 kg, medium rare (probe 54 °C), serve 6:30 pm, roast guide: bench 60 min, oven
  220 °C for 20 min then 180 °C at 22 min/kg, rest 20 min → oven time 77 min; bench from 3:53 pm, oven in 4:53 pm, out 6:10 pm,
  rest until 6:30 pm.

## New concepts these screens must show (agreed with the user)

- **People / who's eating**: each person has a portion size, allergies (hard: red warning chip, blocks nothing
  but warns "Contains peanuts — Ella is allergic") and dislikes (soft: muted note "Sam doesn't like mushrooms").
  A meal's servings come from who's eating (default everyone), and can be overridden.
- **Start cooking** (a sheet on phone, a dialog/drawer on desktop): who's eating (avatar toggles) → servings
  (stepper, auto from portions), weight (input, kg) and doneness (segmented Rare…Well done) when the recipe has a
  per-kg or roast-guide step, serve time (optional; otherwise "start now"), who's cooking (avatar toggles).
  Shows a live preview: "Ingredients scaled ×1.25 · timeline: start 5:10 pm, eat 6:30 pm". Primary: "Start cooking".
- **Step timing rules** (recipe edit): each step may have a timer rule: none, fixed ("8 min"), per kg
  ("22 min per kg + 20 min"), or from the roast guide. Shown in the recipe as a `.rule` pill.
- **Cook mode (live, shared)**: a cook session several people join. Each step is todo / claimed by someone /
  done. Claiming shows the person's avatar ("Dad is on this"). Live: other cooks' ticks and claims appear within
  a second (SignalR push), shown by a small "Live · 3 cooking" indicator with avatars.
  Phone: one step at a time — `.progress` bar, "Step 4 of 9", big `.step__text`, "For this step" ingredients
  (scaled, checkable), the step's `.timer`, claim/assign, bottom `.cook-nav`: Previous | All steps | Next
  (Next becomes "Finish" on the last step, which finishes the cook when nothing is left to ask: no extra to freeze, no step or timer still going; otherwise "Done", which opens the finish screen). Running timers from other steps float as `.timer--mini` chips.
  "All steps" = `.steplist` with states and avatars. Desktop/tablet: three columns — ingredients (checkable) |
  steps (current highlighted, big) | timers + cooks.
- **Takeaway** and **leftovers** meal kinds; **planning board** + drag and drop on desktop (see the existing
  approved designs: phone plan = Tonight card (outlined violet) + week tiles with colour day blocks; desktop =
  sidebar + 7-day × breakfast/lunch/dinner board + "Add to the week" shelf).

## Report format (your final message)

A JSON block: `{"files":[{"file":"m-plan.dc.html","w":390,"h":844,"title":"Plan · phone · light","page":"Phone"}],
"cssGaps":["…"],"notes":["…"]}`. Pages: "Phone", "Desktop", "Flows". Then 3–6 lines of anything the reviewer
should know. Do not publish anything; only write files.

## Icon set (24×24 viewBox, stroke="currentColor", stroke-width 2–2.4, stroke-linecap round, stroke-linejoin round, fill none)

- recipe (pot): `<path d="M4 10h16v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4v-6zM2 10h20"/>`
- freezer (snowflake): `<path d="M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6-9"/>`
- leftovers (box): `<path d="M4 9h16v9a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V9zM3 6h18v3H3z"/>`
- takeaway (bag): `<path d="M5 8h14l-1 12H6L5 8zM9 8V6a3 3 0 0 1 6 0v2"/>`
- vote (ballot): `<path d="M9 12l2 2 4-4M4 5h16v14H4z"/>`
- plus: `<path d="M12 5v14M5 12h14"/>` · close: `<path d="M6 6l12 12M18 6L6 18"/>` · check: `<path d="M5 12l5 5 9-10"/>`
- chevron-left: `<path d="M15 6l-6 6 6 6"/>` · chevron-right: `<path d="M9 6l6 6-6 6"/>` · menu: `<path d="M4 7h16M4 12h16M4 17h16"/>`
- calendar: `<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M3 10h18M8 3v4M16 3v4"/>`
- book (recipes): `<path d="M5 4h11a3 3 0 0 1 3 3v13H8a3 3 0 0 1-3-3z"/><path d="M5 17a3 3 0 0 1 3-3h11"/>`
- search: `<circle cx="11" cy="11" r="7"/><path d="M20 20l-4-4"/>`
- cart: `<path d="M3 4h2l2 12h12l2-8H6"/><circle cx="9" cy="20" r="1.5"/><circle cx="18" cy="20" r="1.5"/>`
- pantry (house): `<path d="M4 21V8l8-5 8 5v13zM9 21v-6h6v6"/>`
- flame (cook): `<path d="M12 3c1 4 6 6 6 11a6 6 0 0 1-12 0c0-3 2-4 2-7 2 1 3 3 3 5 1-2 1-6 1-9z"/>`
- timer: `<circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 2M9 2h6"/>`
- people: `<circle cx="9" cy="8" r="3.5"/><path d="M2.5 20a6.5 6.5 0 0 1 13 0M16 4.5a3.5 3.5 0 0 1 0 7M21.5 20a6.5 6.5 0 0 0-4-6"/>`
- leaf (garden): `<path d="M5 19c0-9 6-14 15-14 0 9-5 15-14 15zM5 19l8-8"/>`
- settings (sliders): `<path d="M4 6h10M18 6h2M4 12h4M12 12h8M4 18h12M20 18h0"/><circle cx="16" cy="6" r="2"/><circle cx="10" cy="12" r="2"/><circle cx="18" cy="18" r="2"/>`
- play: `<path d="M7 5l12 7-12 7z"/>` · pause: `<path d="M8 5v14M16 5v14"/>` · list: `<path d="M8 6h12M8 12h12M8 18h12M4 6h0M4 12h0M4 18h0"/>`
- edit: `<path d="M4 20h4L19 9l-4-4L4 16z"/>` · trash: `<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/>`
- warning: `<path d="M12 3l10 18H2zM12 10v5M12 18h0"/>` · link (external): `<path d="M14 4h6v6M20 4l-9 9M18 14v6H4V6h6"/>`
- grip (fill currentColor, viewBox 0 0 12 18): `<circle cx="3" cy="3" r="1.5"/><circle cx="9" cy="3" r="1.5"/><circle cx="3" cy="9" r="1.5"/><circle cx="9" cy="9" r="1.5"/><circle cx="3" cy="15" r="1.5"/><circle cx="9" cy="15" r="1.5"/>`
- sun / moon (theme): `<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5L19 19M5 19l1.5-1.5M17.5 6.5L19 5"/>` · `<path d="M20 14A8 8 0 1 1 10 4a6 6 0 0 0 10 10z"/>`
- live (dot): use a 10 px circle `background: var(--success)` beside text "Live".
