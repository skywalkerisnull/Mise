# ADR-0007 — Cooking and changing things offline

## Status

Accepted
**Date:** 2026-12-20
**Extends:** ADR-0006 (D1 and D3: more is saved, and more can be changed)

## Context

A phone that can show the week's plan but not the recipe, or the recipe but not its times for a 2.6 kg roast, is no use in a
kitchen without signal. Everything for a planned meal has to be there, with the sums. ADR-0002 keeps rendering on the server,
where the calculators are.

## Decision

- **D1: save everything that's read.** `/offline/data` lists the addresses to save, this week's meals first, each with a stamp
  of what it is made from. The service worker fetches only those whose stamp changed. It holds the household, the roast guides,
  two weeks of meals and the cooks in progress; `/offline/recipes/{id}` is each recipe, in the API's own JSON.
- **D2: the calculators run on the phone, as a second copy.** `js/cook-calc.js` is a port of `CookPlanner`, `RoastCalculator`,
  `StepIngredients`, `QuantityFormatter` and `CookPlanText`. The server's is the rule. `CookCalculatorTests` puts several hundred
  recipes, weights and times to both and compares everything, so one can't change without the other. Running the C# in
  WebAssembly was rejected: ADR-0002 rules it out, and it costs megabytes for a few hundred lines.
- **D3: one static page cooks.** `offline-cook.html` with `js/offline-cook.js` stands in for `/cook`, the start sheet, cook mode
  and adding to the plan, only when Mise doesn't answer. It is the only client-rendered screen.
- **D4: changes wait in a queue** (`js/pwa.js`): votes, pantry, freezer, meals removed, picked, added or cooked, and the steps and
  ingredients of a shared cook. They are the same form posts, sent in order when Mise answers, with a fresh antiforgery token
  and only by the person who made them. Each carries an id in `X-Mise-Change`; `sent_changes` remembers it, so one whose answer
  was lost is not done twice. The server's rules decide: a refused change is dropped and the phone says why.
- **D5: timers belong to the phone** while it is offline. They are not sent: a timer that arrives late is wrong.

## Consequences

- A change to a cooking rule is made twice, and a test fails until it is.
- Clashes go to whoever is sent last, except where the server refuses (the meal has gone, not enough portions).
- The shopping list doesn't work itself out again for a meal changed offline until Mise is back.
- A browser can't sound a timer with the phone locked or the app closed; cook mode keeps the screen on.

## Revisit when

Entra ID and outside access make being offline rare, or a second client-rendered screen is wanted.
