// Cooking without Mise (ADR-0007). sw.js answers these addresses with offline-cook.html when Mise can't be reached, and this
// draws them from what was saved (/offline/data, /offline/recipes/{id}), worked out by js/cook-calc.js:
//
//   /cook                        tonight, the rest of the week, every other recipe
//   /recipes/{id}/prep           the start sheet: who's eating, servings, weight, doneness, when
//   /cook/sessions/{id}          carrying on a shared cook from where this phone last saw it
//   /cook/offline?id=            a cook started on this phone, which carries on here once Mise is back
//   /plan/{week}/add             planning a recipe or a freezer meal (it waits to be sent)
//
// A cook is kept in localStorage, with its recipe and plan, so closing the app loses nothing. In a shared cook each step
// and ingredient also waits to be sent to everyone else. Timers are this phone's own.
(function () {
  'use strict';
  // "Pick one" groups ([data-pick-one]): ticking one unticks the rest, and one always stays ticked. First, so whatever else
  // hears the change (htmx, the sheet) sends the right ticks. Without JavaScript the server takes the one that isn't the usual.
  document.addEventListener('change', function (e) {
    var group = e.target.type === 'checkbox' && e.target.closest('[data-pick-one]');
    if (!group) return;
    group.querySelectorAll('input[type=checkbox]').forEach(function (box) { box.checked = box === e.target; });
  }, true);

  var calc = window.miseCalc, pwa = window.misePwa;
  var COOKS = 'mise-cooks';
  var ICONS = {
    Flame: '<path d="M12 3c1 4 6 6 6 11a6 6 0 0 1-12 0c0-3 2-4 2-7 2 1 3 3 3 5 1-2 1-6 1-9z"/>',
    Timer: '<circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 2M9 2h6"/>',
    Check: '<path d="M5 12l5 5 9-10"/>',
    ChevronLeft: '<path d="M15 6l-6 6 6 6"/>',
    ChevronRight: '<path d="M9 6l6 6-6 6"/>',
    Close: '<path d="M6 6l12 12M18 6L6 18"/>',
    List: '<path d="M8 6h12M8 12h12M8 18h12M4 6h0M4 12h0M4 18h0"/>',
    Play: '<path d="M7 5l12 7-12 7z"/>',
    Pause: '<path d="M8 5v14M16 5v14"/>',
    Recipe: '<path d="M4 10h16v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4v-6zM2 10h20"/>',
    Freezer: '<path d="M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6-9"/>',
    Warning: '<path d="M12 3l10 18H2zM12 10v5M12 18h0"/>',
    Info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h0"/>',
    Minus: '<path d="M5 12h14"/>',
    Plus: '<path d="M12 5v14M5 12h14"/>',
    People: '<circle cx="9" cy="8" r="3.5"/><path d="M2.5 20a6.5 6.5 0 0 1 13 0M16 4.5a3.5 3.5 0 0 1 0 7M21.5 20a6.5 6.5 0 0 0-4-6"/>',
    Cart: '<path d="M3 4h2l2 12h12l2-8H6"/><circle cx="9" cy="20" r="1.5"/><circle cx="18" cy="20" r="1.5"/>',
  };
  var root = document.getElementById('offline-cook');
  var data = null;
  var cook = null;      // the cook on screen
  var view = 'step';
  var step = 1;
  var back = false;     // Mise answers again

  // ---- Small things ----

  function esc(text) { return String(text == null ? '' : text).replace(/[&<>"']/g, function (c) { return '&#' + c.charCodeAt(0) + ';'; }); }
  function icon(name, size) {
    return '<svg width="' + (size || 18) + '" height="' + (size || 18) + '" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + ICONS[name] + '</svg>';
  }
  function act(name, value, label, css, icons) {
    icons = icons || {};
    return '<button type="button" class="btn ' + (css || 'btn--primary') + '" data-act="' + name + '" data-value="' + esc(value) + '" id="oc-' + name + '-' + esc(value) + '">'
      + (icons.before ? icon(icons.before) : '') + esc(label) + (icons.after ? icon(icons.after) : '') + '</button>';
  }
  function link(href, label, css, name) { return '<a class="btn ' + (css || 'btn--primary') + '" href="' + esc(href) + '">' + (name ? icon(name) : '') + esc(label) + '</a>'; }
  function note(text, name) { return '<div class="alert alert--info" role="status">' + icon(name || 'Info') + '<span>' + text + '</span></div>'; }
  function cooks() { try { return JSON.parse(localStorage.getItem(COOKS)) || {}; } catch (e) { return {}; } }
  function keep() {
    if (!cook) return;
    var all = cooks();
    all[cook.id] = cook;
    try { localStorage.setItem(COOKS, JSON.stringify(all)); } catch (e) { /* full: it still works while it's open */ }
  }
  function json(url) { return fetch(url, { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); }); }
  function query(name) { return new URLSearchParams(location.search).get(name); }
  function today() { return calc.local(Date.now()).date; }
  function profileOf(recipe) { return data.profiles.find(function (p) { return p.id === recipe.roastProfileId; }) || null; }
  function heading(title, sub, href, label) {
    return '<div class="toolbar page-header">' + (href ? '<a class="btn-icon" href="' + esc(href) + '" aria-label="' + esc(label) + '">' + icon('ChevronLeft', 20) + '</a>' : '')
      + '<div class="page-header__title"><h1 class="t-h1">' + esc(title) + '</h1>' + (sub ? '<p class="t-small muted">' + esc(sub) + '</p>' : '') + '</div></div>';
  }
  function draw(html) {
    var focus = document.activeElement && root.contains(document.activeElement) ? document.activeElement.id : '';
    root.innerHTML = html;
    if (focus && document.getElementById(focus)) document.getElementById(focus).focus({ preventScroll: true });
  }
  function missing(text) { draw(heading('Not saved on this phone') + '<p>' + text + '</p><p>' + link('/cook', 'What can we cook?', 'btn--secondary') + '</p>'); }

  // ---- /cook ----

  // As StartCookingModel.CookRecipeId: a recipe meal's own recipe, a freezer meal's finishing recipe, else none.
  function cookRecipeId(entry) {
    if (entry.kind === 'MEAL_KIND_RECIPE' || entry.kind === 'MEAL_KIND_UNSPECIFIED' || !entry.kind) return entry.recipeId || '';
    return entry.kind === 'MEAL_KIND_FREEZER' ? entry.finishRecipeId || '' : '';
  }
  function toCook(entry) { return entry.status === 'MEAL_ENTRY_STATUS_PLANNED' && !entry.cooked && !!cookRecipeId(entry); }
  function prepUrl(entry) { return '/recipes/' + cookRecipeId(entry) + '/prep?entry=' + entry.id; }
  function withFreezer(entry) {
    return entry && entry.kind === 'MEAL_KIND_FREEZER' ? 'With the ' + entry.recipeTitle + (entry.frozenPart ? ' (' + entry.frozenPart + ')' : '') + ' from the freezer' : '';
  }

  function home() {
    var now = today();
    var meals = data.entries.filter(function (e) { return toCook(e) && e.date >= now; }).sort(function (a, b) { return a.date < b.date ? -1 : a.date > b.date ? 1 : 0; });
    var tonight = meals.filter(function (e) { return e.date === now; });
    var later = meals.filter(function (e) { return e.date > now; });
    var mine = Object.values(cooks());
    var shared = data.sessions.filter(function (s) { return !mine.some(function (c) { return c.sessionId === s.id; }); });
    var html = heading('Cook');
    if (mine.length + shared.length > 0) {
      html += '<section class="cook-view__section"><h2 class="section-title">Cooking now</h2><div class="list">'
        + mine.map(function (c) { return row(c.sessionId ? '/cook/sessions/' + c.sessionId : '/cook/offline?id=' + c.id, c.title, doneCount(c), 'Flame'); }).join('')
        + shared.map(function (s) { return row('/cook/sessions/' + s.id, s.title, 'Carry on from what this phone last saw', 'Flame'); }).join('') + '</div></section>';
    }
    html += '<section class="tonight" aria-labelledby="tonight-h"><span class="tonight__label">Tonight · ' + esc(calc.dayName(now)) + '</span>';
    if (tonight.length === 0) html += '<h2 class="t-h2" id="tonight-h">Nothing to cook tonight</h2>';
    tonight.forEach(function (e, i) {
      html += (i === 0 ? '<h2 class="t-h2" id="tonight-h">' : '<p class="t-h3">') + esc(e.recipeTitle) + (i === 0 ? '</h2>' : '</p>')
        + (e.finishRecipeTitle ? '<span class="still-needs t-small">Still needs: ' + esc(e.finishRecipeTitle) + '</span>' : '')
        + '<div class="tonight__actions">' + link(prepUrl(e), 'Start cooking', 'btn--primary btn--lg btn--block', 'Flame') + '</div>';
    });
    html += '</section>';
    if (later.length > 0) {
      html += '<section class="cook-view__section"><h2 class="section-title">Coming up</h2><div class="list">'
        + later.map(function (e) { return row(prepUrl(e), e.recipeTitle, calc.dayName(e.date), 'Recipe'); }).join('') + '</div></section>';
    }
    html += '<section class="cook-view__section"><h2 class="section-title">Cook something else</h2><label class="sr-only" for="oc-find">Search recipes</label>'
      + '<input class="input" id="oc-find" type="search" placeholder="Search recipes" autocomplete="off" /><div class="list" id="oc-found">'
      + data.recipes.slice().sort(byTitle).map(function (r) { return row('/recipes/' + r.id + '/prep', r.title, 'Serves ' + r.servings, 'Recipe'); }).join('') + '</div></section>';
    draw(html);
  }
  function byTitle(a, b) { return a.title.localeCompare(b.title); }
  function row(href, title, sub, name) {
    return '<a class="row oc-row" href="' + esc(href) + '"><span class="mag mag--sm">' + icon(name, 18) + '</span><span class="row__body"><span class="row__title">' + esc(title) + '</span><span class="row__sub">' + esc(sub) + '</span></span>' + icon('ChevronRight') + '</a>';
  }
  function doneCount(c) { return Object.keys(c.done).length + ' of ' + c.plan.steps.length + ' steps done'; }

  // ---- /recipes/{id}/prep ----

  var sheet = null; // { recipe, profile, entry, eating, servings, extra, kg, doneness, when, serve }

  // The other recipes of the meal, to cook with it: those saved here that don't need a weight of their own, or whose planned meal
  // keeps one (CookPlanSource.DishesAsync).
  var COURSES = ['COURSE_UNSPECIFIED', 'COURSE_ENTREE', 'COURSE_MAIN', 'COURSE_SAUCE', 'COURSE_SIDE', 'COURSE_DESSERT'];
  function dishesOf(entryId) {
    var dishes = entryId ? data.entries.filter(function (e) { return e.withEntryId === entryId && toCook(e); }) : [];
    dishes.sort(function (a, b) { return COURSES.indexOf(a.course) - COURSES.indexOf(b.course); });
    return Promise.all(dishes.map(function (e) { return json('/offline/recipes/' + cookRecipeId(e)).then(function (r) { return { entry: e, recipe: r }; }, function () { return null; }); }))
      .then(function (all) { return all.filter(Boolean); });
  }

  function prep(id) {
    return Promise.all([json('/offline/recipes/' + id), dishesOf(query('entry'))]).then(function (saved) {
      var recipe = saved[0], dishes = saved[1];
      var entry = data.entries.find(function (e) { return e.id === query('entry') && toCook(e) && cookRecipeId(e) === id; }) || null;
      var profile = profileOf(recipe), local = calc.local(Date.now());
      // As StartCookingModel.Resolve: a meal with a serve time, on a day not yet gone, is served then, and "Eat at a set
      // time" is the default until it's past, even after the evening's cut-off. The address still wins.
      var mealDay = entry && /^\d\d:\d\d$/.test(entry.serveTime || '') && entry.date >= local.date ? { date: entry.date, time: entry.serveTime } : null;
      var mealAhead = mealDay && calc.at(mealDay.date, mealDay.time) > Date.now();
      var typed = Number(query('servings')), wanted = query('doneness');
      wanted = wanted && 'DONENESS_' + wanted.replace(/([a-z])([A-Z])/g, '$1_$2').toUpperCase();
      // As StartCookingModel.Resolve: the address wins; else the weight and doneness the planned meal keeps.
      var keptGrams = entry && calc.needsWeight(recipe) && entry.weightGrams > 0 ? entry.weightGrams : 0;
      if (!(profile && profile.timings.some(function (t) { return t.doneness === wanted; })) && entry && entry.weightGrams > 0) wanted = entry.doneness;
      sheet = {
        recipe: recipe, profile: profile, entry: entry,
        dishes: entry ? dishes.filter(function (d) { return !calc.needsWeight(d.recipe) || kept(d.entry); }) : [], leftOut: entry ? dishes.filter(function (d) { return calc.needsWeight(d.recipe) && !kept(d.entry); }) : [],
        whole: !query('dishes_posted') || query('dishes') === '1',
        eating: query('eaters_posted') ? new URLSearchParams(location.search).getAll('eater') : entry ? entry.eatingIds : data.people.map(function (p) { return p.id; }),
        // Ticked on the sheet; else the meal's (entry.picks); else the recipe's defaults (null).
        picks: query('picks_posted') ? { names: new URLSearchParams(location.search).getAll('pick') } : entry && entry.picks ? entry.picks : null,
        makes: query('makes') === 'eaters' || (query('makes') !== 'recipe' && entry) ? 'eaters' : 'recipe',
        servings: typed >= 1 && typed <= 100 ? typed : null, extra: Number(query('extra') || (entry ? entry.extraToFreeze : 0)) || 0, kg: query('kg') !== null ? query('kg') : keptGrams ? calc.kg(keptGrams) : '',
        doneness: profile ? (profile.timings.some(function (t) { return t.doneness === wanted; }) ? wanted : calc.defaultDoneness(profile)) : 'DONENESS_UNSPECIFIED',
        when: query('when') || (mealAhead ? 'at' : local.hour * 60 + local.minute < 1110 ? 'at' : 'now'),
        serve: query('serve') || (mealDay ? mealDay.time : '18:30'), day: mealDay ? mealDay.date : null,
      };
      // Each dish's pick groups: ticked on the sheet (dpick "{entry id}:{name}" for those in dpicks_posted); else its own picks.
      var params = new URLSearchParams(location.search), posted = params.getAll('dpicks_posted'), dpick = params.getAll('dpick');
      sheet.dishes.forEach(function (d) {
        d.groups = pickGroups(d.recipe);
        d.picks = posted.indexOf(d.entry.id) >= 0
          ? { names: dpick.filter(function (v) { return v.indexOf(d.entry.id + ':') === 0; }).map(function (v) { return v.slice(d.entry.id.length + 1); }) }
          : d.entry.picks || null;
      });
      prepDraw();
    }, function () { missing("This recipe hasn't been saved on this phone yet. Open Mise at home and it saves them all."); });
  }

  // A planned meal keeping a weight to cook with (MealRoasts.Stored).
  function kept(entry) { return entry.weightGrams >= 100 && entry.weightGrams <= 15000; }
  // A roast dish's guide and doneness: its own, else the guide's default (RoastCalculator.DonenessOr).
  function dishRoast(d) {
    if (!calc.needsWeight(d.recipe)) return { profile: null, grams: 0, doneness: 'DONENESS_UNSPECIFIED' };
    var profile = profileOf(d.recipe);
    var doneness = !profile ? 'DONENESS_UNSPECIFIED' : profile.timings.some(function (t) { return t.doneness === d.entry.doneness; }) ? d.entry.doneness : calc.defaultDoneness(profile);
    return { profile: profile, grams: d.entry.weightGrams, doneness: doneness };
  }

  // The same rule as StartCookingModel.Resolve: what the recipe makes, or enough for who's eating.
  function ownServings() {
    return sheet.makes === 'recipe' ? Math.max(sheet.recipe.servings, 1) : eatersServings();
  }
  function eatersServings() {
    var s = sheet, same = s.entry && s.entry.eatingIds.length === s.eating.length && s.eating.every(function (id) { return s.entry.eatingIds.indexOf(id) >= 0; });
    // A freezer meal's finishing recipe is for everyone it should feed, even when the batch ran short.
    var mealServings = s.entry && s.entry.kind === 'MEAL_KIND_FREEZER' ? s.entry.servingsNeeded : s.entry && s.entry.servings;
    if (same && mealServings >= 1) return mealServings;
    if (data.people.length === 0) return Math.max(s.recipe.servings, 1);
    return calc.servingsFor(data.people.filter(function (p) { return s.eating.indexOf(p.id) >= 0; }), s.recipe.servings);
  }

  // What the sheet comes to: { plan } or { error } or neither yet (a weight to type).
  function work(now) {
    var s = sheet, input = { recipe: s.recipe, profile: s.profile, servings: (s.servings || ownServings()) + s.extra, doneness: s.doneness, picks: s.picks };
    if (calc.needsWeight(s.recipe)) {
      if (!s.kg.trim()) return {};
      input.grams = calc.grams(s.kg);
      if (input.grams === null) return { error: 'Weigh it between 0.1 and 15 kg.' };
    }
    if (s.when === 'at') {
      if (!/^\d\d:\d\d/.test(s.serve)) return { error: 'Choose a time to eat, or start now.' };
      var date = s.day || calc.local(now).date;
      input.serve = calc.at(date, s.serve.slice(0, 5));
      if (input.serve <= now) input.serve = calc.at(calc.addDays(date, 1), s.serve.slice(0, 5));
    } else {
      input.start = now;
    }
    var each = s.servings || ownServings(), meal = s.entry;
    return {
      plan: calc.together(input, s.whole ? s.dishes.map(function (d) {
        // A dish with servings of its own keeps them; the rest feed whoever the meal does.
        var roast = dishRoast(d);
        return { recipe: d.recipe, profile: roast.profile, grams: roast.grams, doneness: roast.doneness, servings: d.entry.servingsFixed && d.entry.servings !== meal.servings ? d.entry.servings : each, serve: input.serve, start: input.start, picks: d.picks || null };
      }) : []),
    };
  }

  function prepDraw() {
    var s = sheet, auto = ownServings();
    document.title = 'Start cooking ' + s.recipe.title + ' · Mise';
    var html = heading(s.recipe.title, 'Base recipe serves ' + s.recipe.servings, '/recipes/' + s.recipe.id, 'Back to the recipe')
      + '<form class="start-sheet" id="oc-sheet"><div class="start-sheet__fields">';
    if (withFreezer(s.entry)) html += '<p class="start-sheet__freezer">' + icon('Freezer', 16) + esc(withFreezer(s.entry)) + '</p>';
    if (calc.needsWeight(s.recipe)) {
      html += '<div class="field"><label class="field__label" for="oc-kg">How heavy is the meat?</label><div class="input-unit"><input class="input t-num start-sheet__kg" id="oc-kg" name="kg" inputmode="decimal" autocomplete="off" value="' + esc(s.kg) + '" /><span>kg</span></div><span class="field__hint">From the label on the meat</span></div>';
    }
    if (s.dishes.length > 0) {
      html += '<label class="check-line start-sheet__dishes" for="oc-dishes"><input type="checkbox" id="oc-dishes" name="dishes" value="1"' + (s.whole ? ' checked' : '') + ' /><span><b>Cook the whole meal</b><span class="field__hint">With '
        + esc(s.dishes.map(function (d) { return d.recipe.title; }).join(', ')) + ', all ready together.</span></span></label>';
      // As StartCookingSheet: each dish's pick groups under it, kept (hidden) while this recipe is cooked alone.
      s.dishes.forEach(function (d, di) {
        if (!d.groups.length) return;
        html += '<div class="start-sheet__dish-picks" id="oc-dish-' + di + '"' + (s.whole ? '' : ' hidden') + '>'
          + d.groups.map(function (g, gi) { return pickFieldset('oc-dpick-' + di + '-' + gi, d.recipe.title + ' · ' + g.name, g.lines, 'dpick', d.entry.id + ':', d.picks); }).join('') + '</div>';
      });
    }
    if (data.people.length > 0) {
      html += '<div class="field eaters" id="oc-eaters" role="group" aria-labelledby="oc-eating"' + (s.makes === 'recipe' ? ' hidden' : '') + '><span id="oc-eating" class="field__label">Who\'s eating</span><div class="eaters__people">'
        + data.people.map(function (p, i) {
          return '<label class="person-toggle person-check"><input type="checkbox" class="sr-only" name="eater" id="oc-eater-' + i + '" value="' + p.id + '"' + (s.eating.indexOf(p.id) >= 0 ? ' checked' : '') + ' />'
            + '<span class="avatar p' + 'abcde'.charAt((p.avatarColour || 1) - 1) + ' avatar--lg" aria-hidden="true">' + esc(p.name.charAt(0).toUpperCase()) + '</span><span>' + esc(p.name) + '</span></label>';
        }).join('') + '</div></div>';
    }
    var groups = pickGroups(s.recipe);
    groups.forEach(function (g, gi) { html += pickFieldset('oc-pick-' + gi, g.name, g.lines, 'pick', '', s.picks); });
    s.hasPicks = groups.length > 0;
    html += '<div class="field"><span class="field__label" id="oc-makes">How much</span><div class="segmented segmented--radios" role="radiogroup" aria-labelledby="oc-makes">'
      + radio('makes', 'recipe', 'What the recipe makes · ' + s.recipe.servings, s.makes === 'recipe')
      + (data.people.length > 0 || s.entry ? radio('makes', 'eaters', (s.entry ? 'For the meal' : 'For who\'s eating') + ' · ' + eatersServings(), s.makes === 'eaters') : '') + '</div></div>';
    html += '<div class="start-sheet__servings">' + number('servings', 'Servings', s.servings, 1, auto) + number('extra', 'Extra to freeze', s.extra, 0, '') + '</div>';
    if (s.profile) {
      html += '<div class="field"><span class="field__label" id="oc-done">Doneness</span><div class="segmented segmented--radios" role="radiogroup" aria-labelledby="oc-done">'
        + s.profile.timings.map(function (t) { return radio('doneness', t.doneness, calc.donenessName(t.doneness), t.doneness === s.doneness); }).join('') + '</div><span class="field__hint" id="oc-probe"></span></div>';
    }
    html += '<div class="field"><span class="field__label" id="oc-when">When</span><div class="segmented segmented--radios" role="radiogroup" aria-labelledby="oc-when">'
      + radio('when', 'at', 'Eat at a set time', s.when === 'at') + radio('when', 'now', 'Start now', s.when === 'now') + '</div>'
      + '<div class="start-sheet__serve"><label for="oc-serve" class="t-small muted">Serve at</label><input id="oc-serve" class="input t-num" type="time" name="serve" value="' + esc(s.serve) + '" /></div></div>'
      + '</div><section class="start-sheet__preview" id="oc-preview" aria-live="polite" aria-label="Your timeline"></section>'
      + '<div class="start-sheet__actions"><button type="submit" class="btn btn--primary btn--lg" id="oc-start">' + icon('Flame') + 'Start cooking</button></div></form>';
    draw(html);
    preview();
  }
  // A recipe's pick groups in its order (IngredientPicking.Groups).
  function pickGroups(recipe) {
    var groups = [];
    recipe.ingredients.forEach(function (l) {
      if (!l.pickGroup) return;
      var g = groups.find(function (x) { return x.name.toLowerCase() === l.pickGroup.toLowerCase(); });
      if (!g) groups.push(g = { name: l.pickGroup, lines: [] });
      g.lines.push(l);
    });
    return groups;
  }
  function pickFieldset(groupId, label, lines, name, prefix, picks) {
    return '<fieldset class="field start-sheet__picks" aria-labelledby="' + groupId + '"><span class="field__label" id="' + groupId + '">' + esc(label) + (lines[0].pickOne ? ' · pick one' : '') + '</span><div class="start-sheet__pick-list"' + (lines[0].pickOne ? ' data-pick-one' : '') + '>'
      + lines.map(function (l, n) {
        var id = groupId + '-' + n;
        return '<label class="check-line" for="' + id + '"><input type="checkbox" id="' + id + '" name="' + name + '" value="' + esc(prefix + l.name) + '"' + (calc.usesLine(l, lines, picks) ? ' checked' : '') + ' /><span>' + esc(l.name.charAt(0).toUpperCase() + l.name.slice(1)) + '</span></label>';
      }).join('') + '</div></fieldset>';
  }
  // The names a dish's ticks come to (IngredientPicking.Resolve), lower case and sorted, to tell a change from the planned picks.
  function resolved(recipe, picks) {
    return recipe.ingredients.filter(function (l) { return l.pickGroup && calc.usesLine(l, recipe.ingredients, picks); })
      .map(function (l) { return l.name.trim().toLowerCase(); }).filter(function (n, i, all) { return all.indexOf(n) === i; }).sort().join('\n');
  }
  function number(name, label, value, min, placeholder) {
    return '<div class="field field--stepper"><div class="field__text"><label class="field__label" for="oc-' + name + '">' + label + '</label><span class="field__hint" id="oc-' + name + '-hint"></span></div><div class="stepper">'
      + '<button type="button" class="btn-icon" data-by="-1" data-for="oc-' + name + '" aria-label="' + (min ? 'One fewer serving' : 'One fewer to freeze') + '">' + icon('Minus') + '</button>'
      + '<input id="oc-' + name + '" class="stepper__value input" type="number" name="' + name + '" min="' + min + '" max="100" inputmode="numeric" value="' + (value === null ? '' : value) + '" placeholder="' + placeholder + '" />'
      + '<button type="button" class="btn-icon" data-by="1" data-for="oc-' + name + '" aria-label="' + (min ? 'One more serving' : 'One more to freeze') + '">' + icon('Plus') + '</button></div></div>';
  }
  function radio(name, value, label, on) { return '<label><input type="radio" id="oc-' + name + '-' + value + '" name="' + name + '" value="' + value + '"' + (on ? ' checked' : '') + ' />' + esc(label) + '</label>'; }

  function preview() {
    var s = sheet, now = Date.now(), result = work(now), html = '', eating = data.people.filter(function (p) { return s.eating.indexOf(p.id) >= 0; });
    document.getElementById('oc-servings').placeholder = ownServings();
    var eaters = document.getElementById('oc-eaters');
    if (eaters) eaters.hidden = s.makes === 'recipe';
    document.getElementById('oc-servings-hint').textContent = s.makes === 'recipe' ? (s.servings ? 'The recipe makes ' + s.recipe.servings + '. You changed it to ' + s.servings + '.' : 'As the recipe is written.') : eating.length ? (s.servings ? 'You changed it to ' + s.servings + '.' : 'From who\'s eating and their portions.') : 'The recipe serves ' + s.recipe.servings + '.';
    document.getElementById('oc-extra-hint').textContent = s.extra > 0 ? 'Plus ' + s.extra + ' extra to freeze' : 'Cook extra portions for the freezer.';
    if (s.profile) document.getElementById('oc-probe').textContent = calc.donenessHint(s.profile, s.doneness);
    var plan = result.plan;
    if (result.error) html = '<div class="alert alert--error" role="alert">' + icon('Warning') + '<span>' + esc(result.error) + '</span></div>';
    else if (!plan) html = '<p class="muted">Enter the weight to see the timeline and what you\'ll need.</p>';
    else {
      var late = s.when === 'at' && calc.lateWarning(plan, now);
      html = late ? '<div class="alert alert--warn" role="status">' + icon('Warning') + '<span>' + esc(late) + '</span></div>'
        : note('<b>' + esc(calc.scaleText(plan)) + '</b><br />' + esc(calc.summary(plan, now)));
      (plan.clashes || []).forEach(function (c) { html += '<div class="alert alert--warn" role="status">' + icon('Warning') + '<span>' + esc(calc.clashText(c)) + '</span></div>'; });
      if (s.whole && s.leftOut.length) html += '<div class="alert alert--warn" role="status">' + icon('Warning') + '<span>' + esc(s.leftOut.map(function (d) { return d.recipe.title; }).join(', ')) + ': start separately, with its own weight.</span></div>';
      html += needs(plan);
      if (plan.roast || plan.dishes || (plan.heat && plan.heat.length)) html += '<div class="card card--plain start-sheet__timeline"><div class="section-head"><h3 class="t-h3">Your timeline</h3>' + (plan.roast ? '<span class="rule">' + icon('Timer', 14) + esc(s.profile.name) + '</span>' : '') + '</div>' + timeline(calc.rows(plan, s.profile)) + '</div>';
    }
    document.getElementById('oc-preview').innerHTML = html;
    document.getElementById('oc-start').disabled = !plan;
  }
  // As CookNeeds: everything the plan uses, by dish for a whole meal.
  function needs(plan) {
    if (!plan.ingredients.length) return '';
    var first = 0;
    return '<div class="card card--plain start-needs"><h3 class="t-h3">What you\'ll need</h3>' + (plan.dishes || [{ ingredientCount: plan.ingredients.length }]).map(function (d) {
      var lines = plan.ingredients.slice(first, first += d.ingredientCount);
      return lines.length ? '<div class="ing-group">' + (d.title ? '<h4 class="ing-group__title">' + esc(d.title) + '</h4>' : '') + needsList(lines) + '</div>' : '';
    }).join('') + '</div>';
  }
  function needsList(lines) {
    return '<ul class="ingredient-list">' + lines.map(function (i) {
      return '<li class="ing"><span class="ing__qty">' + esc(calc.amount(i)) + '</span><span class="ing__name">' + esc(i.name) + (i.note ? '<span class="muted">, ' + esc(i.note) + '</span>' : '') + '</span></li>';
    }).join('') + '</ul>';
  }
  function timeline(rows, now) {
    var next = now && rows.find(function (r) { return r.start > now; });
    return '<ol class="list list--divided cook-timeline">' + rows.map(function (r) {
      var done = now && r !== next && r.start + r.minutes * 60000 <= now;
      return '<li class="row' + (done ? ' row--done' : '') + (r === next ? ' row--selected' : '') + '"><span class="t-num cook-timeline__time">' + esc(r.time) + '</span><span class="row__body"><span class="row__title">' + esc(r.title) + '</span>'
        + (r.sub ? '<span class="row__sub">' + esc(r.sub) + '</span>' : '') + '</span>' + (done ? '<span class="check check--on" role="img" aria-label="Done">' + icon('Check', 16) + '</span>' : r === next ? '<span class="chip chip--accent">Next</span>' : '') + '</li>';
    }).join('') + '</ol>';
  }

  function readSheet() {
    var form = document.getElementById('oc-sheet'), f = new FormData(form), s = sheet, typed = Number(f.get('servings')), extra = Number(f.get('extra'));
    s.eating = f.getAll('eater');
    if (s.hasPicks) s.picks = { names: f.getAll('pick') };
    s.makes = f.get('makes') || 'recipe';
    s.servings = typed >= 1 && typed <= 100 ? Math.round(typed) : null;
    s.extra = extra >= 0 && extra <= 100 ? Math.round(extra) : 0;
    s.kg = f.get('kg') || '';
    if (s.profile) s.doneness = f.get('doneness');
    if (s.dishes.length) s.whole = f.get('dishes') === '1';
    var dpick = f.getAll('dpick');
    s.dishes.forEach(function (d, di) {
      if (!d.groups.length) return;
      d.picks = { names: dpick.filter(function (v) { return v.indexOf(d.entry.id + ':') === 0; }).map(function (v) { return v.slice(d.entry.id.length + 1); }) };
      var box = document.getElementById('oc-dish-' + di);
      if (box) box.hidden = !s.whole;
    });
    s.when = f.get('when');
    s.serve = f.get('serve');
  }
  // The same choices as the real start sheet's address, for when Mise is back.
  function sheetUrl() {
    var s = sheet, q = new URLSearchParams();
    if (data.people.length > 0) { q.append('eaters_posted', '1'); s.eating.forEach(function (id) { q.append('eater', id); }); }
    if ((s.makes === 'recipe') !== !s.entry) q.append('makes', s.makes);
    if (s.hasPicks && s.picks) { q.append('picks_posted', '1'); s.picks.names.forEach(function (n) { q.append('pick', n); }); }
    if (s.servings) q.append('servings', s.servings);
    if (s.kg) q.append('kg', s.kg);
    if (s.profile) q.append('doneness', calc.donenessName(s.doneness).replace(/ (\w)/g, function (m, c) { return c.toUpperCase(); }));
    q.append('extra', s.extra);
    if (s.entry) { q.append('entry', s.entry.id); q.append('week', s.entry.date); if (s.dishes.length && !s.whole) q.append('dishes_posted', '1');
      s.dishes.forEach(function (d) {
        if (!d.groups.length || !d.picks) return;
        q.append('dpicks_posted', d.entry.id);
        d.picks.names.forEach(function (n) { q.append('dpick', d.entry.id + ':' + n); });
      });
    }
    q.append('when', s.when);
    if (s.when === 'at') q.append('serve', s.serve);
    return '/recipes/' + s.recipe.id + '/prep?' + q;
  }

  function begin() {
    var plan = work(Date.now()).plan, s = sheet;
    if (!plan) return;
    // As the online start: a dish ticked differently from its plan has its picks saved back, sent once Mise answers.
    if (s.whole && s.entry) {
      s.dishes.forEach(function (d) {
        if (!d.groups.length || !d.picks || resolved(d.recipe, d.picks) === resolved(d.recipe, d.entry.picks || null)) return;
        pwa.queue('/plan/entries/' + d.entry.id + '/picks', [['date', d.entry.date]].concat(d.picks.names.map(function (n) { return ['pick', n]; })), d.recipe.title + ': picks', { user: data.user });
        d.entry.picks = d.picks;
      });
    }
    // As the online start: the weight weighed (and doneness) are kept on the planned meal, sent once Mise answers.
    if (s.entry && s.entry.kind === 'MEAL_KIND_RECIPE' && calc.needsWeight(s.recipe)) {
      var grams = calc.grams(s.kg), doneness = s.profile ? s.doneness : 'DONENESS_UNSPECIFIED';
      if (grams !== null && (grams !== (s.entry.weightGrams || 0) || doneness !== (s.entry.doneness || 'DONENESS_UNSPECIFIED'))) {
        pwa.queue('/plan/entries/' + s.entry.id + '/roast', [['date', s.entry.date], ['kg', calc.kg(grams)]]
          .concat(s.profile ? [['doneness', calc.donenessName(doneness).replace(/ (\w)/g, function (m, c) { return c.toUpperCase(); })]] : []), s.recipe.title + ': meat weight', { user: data.user });
        s.entry.weightGrams = grams;
        s.entry.doneness = doneness;
      }
    }
    cook = {
      id: 'phone-' + Date.now().toString(36), sessionId: null, title: s.recipe.title, recipeId: s.recipe.id, entryId: s.entry ? s.entry.id : null, date: s.entry ? s.entry.date : null,
      slot: s.entry ? s.entry.slot : null, profile: s.profile, plan: plan, servings: plan.servings - s.extra, extra: s.extra, done: {}, taken: {}, ticks: {}, timers: [],
    };
    keep();
    history.replaceState(null, '', '/cook/offline?id=' + cook.id);
    show('step', 1);
  }

  // ---- A shared cook, from what this phone last saw plus what it has done since ----

  function shared(id) {
    var session = data.sessions.find(function (s) { return s.id === id; });
    var kept = cooks()['session-' + id];
    if (!session && !kept) return missing("This phone hasn't seen this cook. You can start from the recipe instead.");
    if (session) {
      cook = {
        id: 'session-' + id, sessionId: id, title: session.title, recipeId: session.recipeId, entryId: session.mealEntryId || null, date: null, slot: null, plan: session.plan,
        profile: session.plan.roast ? data.profiles.find(function (p) { return p.id === session.plan.roast.profileId; }) || null : null,
        servings: session.servings, extra: session.extraToFreeze, done: {}, taken: {}, ticks: {},
        timers: kept ? kept.timers : session.timers.filter(function (t) { return t.state === 'COOK_TIMER_STATE_RUNNING' || t.state === 'COOK_TIMER_STATE_PAUSED' || t.state === 'COOK_TIMER_STATE_DONE'; }).map(function (t) {
          var paused = t.state === 'COOK_TIMER_STATE_PAUSED';
          return { step: t.stepNumber, label: t.label, seconds: t.durationSeconds, ends: paused ? null : Date.parse(t.endTime), left: paused ? t.remainingSeconds : null };
        }),
      };
      session.plan.steps.forEach(function (s) {
        if (s.doneByPersonId) cook.done[s.number] = true;
        else if (s.claimedByPersonId && s.claimedByPersonId !== data.me) cook.taken[s.number] = (data.people.find(function (p) { return p.id === s.claimedByPersonId; }) || { name: 'Someone' }).name;
      });
      session.tickedIngredients.forEach(function (i) { cook.ticks[i] = true; });
    } else {
      cook = kept;
    }
    pwa.waiting().forEach(function (change) {
      var m = new RegExp('^/cook/sessions/' + id + '/(steps|ingredients)/(\\d+)/').exec(change.url);
      if (!m) return;
      var value = change.fields.length ? change.fields[0][1] : '';
      if (m[1] === 'steps') set(cook.done, m[2], value !== 'true'); else set(cook.ticks, m[2], value !== 'false');
    });
    keep();
    var tail = location.pathname.split('/')[4];
    show(['steps', 'ingredients', 'timeline', 'finish'].indexOf(tail) >= 0 ? tail : 'step', Number(query('step')) || current());
    var start = Number(sessionStorage.getItem('mise-start-timer'));
    sessionStorage.removeItem('mise-start-timer');
    if (start) startTimer(start);
  }
  function set(map, key, on) { if (on) map[key] = true; else delete map[key]; }
  function current() {
    var s = cook.plan.steps.find(function (x) { return !cook.done[x.number]; });
    return s ? s.number : cook.plan.steps.length;
  }

  // ---- Cook mode ----

  var shownAt = 0;
  function show(which, number) {
    view = which;
    shownAt = Date.now();
    step = Math.max(1, Math.min(cook.plan.steps.length, number || step));
    document.title = 'Cooking ' + cook.title + ' · Mise';
    document.body.classList.add('oc-cooking');
    var url = new URL(location.href);
    if (cook.sessionId) url.pathname = '/cook/sessions/' + cook.sessionId + (which === 'step' ? '' : '/' + which);
    else url.searchParams.set('view', which);
    url.searchParams.set('step', step);
    history.replaceState(null, '', url);
    cookDraw();
    window.scrollTo(0, 0);
    if (window.miseCook) window.miseCook.keepAwake();
  }

  function cookDraw() {
    var title = { steps: 'All steps', ingredients: 'Ingredients' }[view] || cook.title;
    var html = '<header class="m-header cook-header">' + (view === 'step' ? '<a class="btn-icon" href="/cook" aria-label="Leave cook mode">' + icon('Close', 20) + '</a>'
      : '<button type="button" class="btn-icon" data-act="view" data-value="step" aria-label="Back to step ' + step + '">' + icon('ChevronLeft', 20) + '</button>')
      + '<h1 class="t-h3 cook-header__title">' + esc(title) + '</h1></header>';
    if (back && cook.sessionId) html += '<div class="cook-phone oc-back">' + note("You're back online. Your timers stay here until you go back to the shared cook.") + act('rejoin', '', 'Back to the shared cook', 'btn--secondary') + '</div>';
    html += { step: stepView, steps: stepsView, ingredients: ingredientsView, timeline: timelineView, finish: finishView }[view]();
    draw('<div class="cook-mode">' + html + '</div>');
    ticking();
  }

  function progress() {
    return '<div class="progress" role="img" aria-label="' + esc(doneCount(cook)) + '">' + cook.plan.steps.map(function (s) {
      return '<span class="' + (cook.done[s.number] ? 'is-done' : s.number === step ? 'is-current' : cook.taken[s.number] ? 'is-claimed' : '') + '"></span>';
    }).join('') + '</div>';
  }

  function state(t, now) { return t.ends === null ? (t.left > 0 ? 'paused' : 'stopped') : t.ends <= now ? 'done' : 'running'; }
  function left(t, now) { return t.ends !== null ? Math.max(0, Math.ceil((t.ends - now) / 1000)) : t.left || t.seconds; }
  function timerFor(number) { return cook.timers.find(function (t) { return t.step === number; }); }

  function timerCard(t, index, seconds) {
    var s = t ? state(t, Date.now()) : 'none', name = t ? t.label : calc.clause(cook.plan.steps[step - 1].text);
    var buttons = s === 'running' ? act('pause', index, 'Pause', 'btn--secondary', { before: 'Pause' })
      : s === 'done' ? act('stop', index, 'Stop alarm') : act('start', step, s === 'paused' ? 'Resume' : 'Start', 'btn--primary', { before: 'Play' });
    if (s === 'running' || s === 'paused') buttons += act('stop', index, 'Reset', 'btn--ghost');
    return '<div class="timer cook-timer' + (s === 'none' || s === 'stopped' ? '' : ' timer--' + s) + '" role="timer" aria-label="' + esc(name) + '" data-timer="' + index + '"><span class="timer__body"><span class="timer__label">' + esc(name)
      + '</span><span class="timer__time">' + calc.countdown(t ? left(t, Date.now()) : seconds) + '</span></span><span class="timer__actions">' + buttons + '</span></div>';
  }

  function stepView() {
    var s = cook.plan.steps[step - 1], now = Date.now(), total = cook.plan.steps.length;
    var html = '<div class="cook-phone">' + progress();
    var others = cook.timers.map(function (t, i) { return [t, i]; }).filter(function (x) { return x[0].step !== step && state(x[0], now) !== 'stopped'; });
    html += others.map(function (x) { return timerCard(x[0], x[1]); }).join('');
    if (!s) return html + '<p class="muted">This recipe has no method steps.</p></div>' + nav(total);
    html += '<section class="step" aria-labelledby="step-h"><div class="step__head"><span class="step__count" id="step-h">Step ' + s.number + ' of ' + total + '</span>' + (s.dish ? '<span class="chip cook-dish">' + esc(s.dish) + '</span>' : '')
      + (s.minutes > 0 ? '<span class="rule">' + icon('Timer', 14) + s.minutes + ' min</span>' : '') + '</div><p class="step__text">' + esc(s.text) + '</p>'
      + (cook.plan.roast || s.minutes > 0 ? '<p class="t-small muted">Around ' + esc(calc.clock(Date.parse(s.startTime))) + (s.timingNote ? ' · ' + esc(s.timingNote) : '') + '</p>' : '')
      + (cook.done[s.number] ? '<p class="t-small muted">Done. ' + act('undo', s.number, 'Not done yet', 'btn--ghost btn--sm') + '</p>' : cook.taken[s.number] ? '<p class="t-small muted">' + esc(cook.taken[s.number]) + ' is on this</p>' : '') + '</section>';
    if (s.ingredientIndexes.length > 0) html += '<section class="cook-step-ings" aria-labelledby="ings-h"><h2 class="section-title" id="ings-h">For this step</h2>' + s.ingredientIndexes.map(tick).join('') + '</section>';
    if (s.minutes > 0) { var t = timerFor(s.number); html += timerCard(t, t ? cook.timers.indexOf(t) : 'new', s.minutes * 60); }
    html += '<div class="cook-view__chips">' + act('view', 'ingredients', 'Ingredients', 'btn--secondary btn--sm') + act('view', 'timeline', 'Timeline', 'btn--secondary btn--sm') + '</div>';
    return html + '</div>' + nav(total);
  }
  function nav(total) {
    return '<nav class="cook-nav" aria-label="Steps">' + (step > 1 ? act('step', step - 1, 'Previous', 'btn--ghost', { before: 'ChevronLeft' }) : '<span></span>')
      + act('view', 'steps', 'All steps', 'btn--ghost', { before: 'List' }) + act('next', step, canFinish() ? 'Finish' : step >= total ? 'Done' : 'Next', 'btn--primary', { after: step >= total ? 'Check' : 'ChevronRight' }) + '</nav>';
  }
  function tick(index) {
    var line = cook.plan.ingredients[index], on = !!cook.ticks[index], from = calc.scaledFrom(line, calc.scaleOf(cook.plan, index)), amount = calc.amount(line);
    return '<button type="button" class="row cook-tick' + (on ? ' row--done' : '') + '" role="checkbox" aria-checked="' + on + '" data-act="tick" data-value="' + index + '" id="oc-tick-' + index + '"><span class="check' + (on ? ' check--on' : '') + '">' + (on ? icon('Check', 16) : '')
      + '</span><span class="row__body"><span class="row__title">' + esc((amount ? amount + ' ' : '') + line.name + (line.note ? ', ' + line.note : '')) + '</span>' + (from ? '<span class="row__sub">' + esc(from) + '</span>' : '') + '</span></button>';
  }
  function single() { return '<div class="cook-nav cook-nav--single">' + act('view', 'step', 'Back to step ' + step, 'btn--primary btn--lg btn--block') + '</div>'; }
  function stepsView() {
    return '<div class="cook-body">' + progress() + '<ol class="steplist cook-steplist">' + cook.plan.steps.map(function (s) {
      var done = !!cook.done[s.number];
      return '<li class="steplist__item' + (done ? ' steplist__item--done' : '') + (s.number === step ? ' steplist__item--current' : '') + '"><span class="method__num' + (done ? ' method__num--done' : '') + '">' + (done ? icon('Check') : s.number) + '</span><span class="steplist__text">'
        + '<button type="button" class="link-btn oc-step" data-act="step" data-value="' + s.number + '">' + esc(s.text) + '</button>' + (s.dish ? '<span class="t-small muted cook-dish">' + esc(s.dish) + '</span>' : '') + (s.minutes > 0 ? '<span class="rule">' + icon('Timer', 14) + s.minutes + ' min</span>' : '') + '</span><span class="steplist__time t-small muted">' + esc(calc.clock(Date.parse(s.startTime))) + '</span></li>';
    }).join('') + '</ol></div>' + single();
  }
  function ingredientsView() { return '<div class="cook-body cook-ingredients"><p class="muted">' + esc(calc.scaleText(cook.plan)) + '</p>' + cook.plan.ingredients.map(function (x, i) { return tick(i); }).join('') + '</div>' + single(); }
  function timelineView() {
    return '<div class="cook-body"><p class="muted">Serve ' + esc(calc.clock(Date.parse(cook.plan.serveTime))) + (cook.plan.roast ? ' · probe ' + cook.plan.roast.targetCoreC + ' °C' : '') + '</p>'
      + '<p class="t-h2" id="oc-next"></p>' + timeline(calc.rows(cook.plan, cook.profile), Date.now()) + '</div>' + single();
  }

  // As CookSessionModel.CanFinishNow: the last step leaves nothing to ask, so its button finishes the cook.
  function canFinish() {
    return cook.extra === 0 && !cook.taken[step]
      && cook.plan.steps.every(function (s) { return s.number <= step && (s.number === step || cook.done[s.number]); })
      && !cook.timers.some(function (t) { return ['running', 'paused'].indexOf(state(t, Date.now())) >= 0; });
  }

  function finishView() {
    var html = '<div class="cook-body cook-finish-body">' + progress() + '<section class="cook-finish__head"><h2 class="t-display">Ready to eat</h2><p class="muted">' + esc(doneCount(cook)) + '. ' + cook.servings + ' to eat' + (cook.extra > 0 ? ', ' + cook.extra + ' to freeze' : '') + '.</p></section><form id="oc-finish" class="cook-finish form-stack">';
    if (data.parent) {
      if (cook.entryId) html += checkbox('cooked', 'Mark as cooked');
      if (cook.extra > 0) html += checkbox('freeze', 'Freeze ' + (cook.extra === 1 ? '1 portion' : cook.extra + ' portions'));
    } else if (cook.entryId) html += '<p class="muted">Ask a parent to mark it cooked.</p>';
    if (cook.sessionId) html += '<div class="field"><label class="field__label" for="oc-note">How was it? <span class="muted">Optional</span></label><textarea class="textarea" id="oc-note" name="note" maxlength="500" rows="3"></textarea></div>';
    return html + '<button type="submit" class="btn btn--primary btn--lg btn--block" id="oc-done">Finish</button></form></div>' + single();
  }
  function checkbox(name, label) {
    return '<label class="row check-row check-label"><input type="checkbox" name="' + name + '" value="on" checked class="sr-only" /><span class="check" aria-hidden="true">' + icon('Check', 16) + '</span><span class="row__body"><span class="row__title">' + esc(label) + '</span></span></label>';
  }

  function finishForm(form) {
    var f = new FormData(form);
    finish(f.get('cooked') === 'on', f.get('freeze') === 'on' ? cook.extra : 0, f.get('note') || '');
  }
  function finish(cooked, freeze, note) {
    var options = { user: data.user, undo: false };
    if (cook.sessionId) {
      pwa.queue('/cook/sessions/' + cook.sessionId + '/finish', [['freeze', String(freeze)], ['note', note]].concat(cooked ? [['cooked', 'on']] : []), cook.title + ': finished', options);
    } else if (cooked) {
      // Marking it cooked also freezes the meal's extra, so it's told how much that came to.
      pwa.queue('/plan/entries/' + cook.entryId + '/cook', [['date', cook.date], ['extra', String(freeze)]], cook.title + ': cooked', options);
    } else if (freeze > 0) {
      pwa.queue('/freezer', [['recipeId', cook.recipeId], ['containers', '1'], ['portions', String(freeze)], ['frozenOn', today()]], 'Freeze ' + freeze + ' of ' + cook.title, options);
    }
    pwa.forget(cook.id);
    location.href = '/cook';
  }

  // ---- Timers ----

  var rang = {}, clockTimer = null, lastLook = Date.now();

  function startTimer(number) {
    var t = timerFor(number), s = cook.plan.steps[number - 1], now = Date.now();
    if (!t) { t = { step: number, label: calc.clause(s.text), seconds: s.minutes * 60, ends: null, left: 0 }; cook.timers.push(t); }
    t.ends = now + (t.left || t.seconds) * 1000;
    t.left = null;
    keep();
    cookDraw();
  }

  function ticking() {
    if (!clockTimer) clockTimer = setInterval(beat, 500);
    beat(true);
  }
  function beat(drawn) {
    if (!cook) return;
    var now = Date.now(), over = false;
    cook.timers.forEach(function (t, i) {
      if (state(t, now) !== 'done') { delete rang[i]; return; }
      // Three beeps every eight seconds until someone stops it.
      if (!rang[i]) over = true;
      if (!rang[i] || now - rang[i] > 8000) { rang[i] = now; if (window.miseCook) window.miseCook.chime(); }
    });
    if (over && drawn !== true && view === 'step') { cookDraw(); return; }
    root.querySelectorAll('[data-timer]').forEach(function (el) {
      var t = cook.timers[Number(el.dataset.timer)];
      if (t) el.querySelector('.timer__time').textContent = calc.countdown(left(t, now));
    });
    var line = document.getElementById('oc-next');
    if (line) {
      var rows = calc.rows(cook.plan, cook.profile), next = rows.find(function (r) { return r.start > now; });
      line.textContent = next ? next.title + ' in ' + calc.countdown(Math.ceil((next.start - now) / 1000)) : 'Time to eat.';
      if (rows.some(function (r) { return r.start > lastLook && r.start <= now; })) { if (window.miseCook) window.miseCook.chime(); lastLook = now; cookDraw(); }
    }
    lastLook = now;
  }

  // ---- What's pressed ----

  function send(path, fields, label) { if (cook.sessionId) pwa.queue('/cook/sessions/' + cook.sessionId + path, fields, label, { user: data.user, undo: false }); }
  function complete(number, done) {
    if (!!cook.done[number] === done) return;
    set(cook.done, number, done);
    send('/steps/' + number + '/complete', done ? [] : [['reopen', 'true']], 'Step ' + number + (done ? ' done' : ' not done'));
  }

  var ACTS = {
    view: function (v) { show(v, step); },
    step: function (v) { show('step', Number(v)); },
    next: function () {
      var last = canFinish();
      if (last && Date.now() - shownAt < 700) return; // the second tap of a double tap on "Next"
      if (cook.plan.steps.length > 0 && !cook.taken[step]) complete(step, true);
      keep();
      if (last) { finish(!!(data.parent && cook.entryId), 0, ''); return; }
      if (step >= cook.plan.steps.length) show('finish', step); else show('step', step + 1);
    },
    undo: function (v) { complete(Number(v), false); keep(); cookDraw(); },
    tick: function (v) {
      var on = !cook.ticks[v];
      set(cook.ticks, v, on);
      send('/ingredients/' + v + '/tick', [['ticked', String(on)]], (on ? 'Got ' : 'Not got ') + cook.plan.ingredients[v].name);
      keep();
      cookDraw();
    },
    start: function (v) { startTimer(Number(v)); },
    pause: function (v) { var t = cook.timers[v]; t.left = left(t, Date.now()); t.ends = null; keep(); cookDraw(); },
    stop: function (v) { var t = cook.timers[v]; t.ends = null; t.left = 0; delete rang[v]; keep(); cookDraw(); },
    rejoin: function () { pwa.forget(cook.id); location.reload(); },
    plan: function (v) { plan(v); },
  };

  root.addEventListener('click', function (event) {
    var by = event.target.closest('[data-by]');
    if (by) {
      var input = document.getElementById(by.dataset.for), from = Number(input.value || input.placeholder || 0);
      input.value = Math.max(Number(input.min), Math.min(Number(input.max), from + Number(by.dataset.by)));
      readSheet(); preview();
      return;
    }
    var b = event.target.closest('[data-act]');
    if (b) ACTS[b.dataset.act](b.dataset.value);
  });
  root.addEventListener('input', function (event) {
    if (event.target.closest('#oc-sheet')) { readSheet(); preview(); }
    if (event.target.id === 'oc-find') {
      var want = event.target.value.trim().toLowerCase();
      document.querySelectorAll('#oc-found > *').forEach(function (r) { r.style.display = r.textContent.toLowerCase().indexOf(want) >= 0 ? '' : 'none'; });
    }
  });
  root.addEventListener('submit', function (event) {
    event.preventDefault();
    if (event.target.id === 'oc-sheet') { readSheet(); begin(); }
    if (event.target.id === 'oc-finish') finishForm(event.target);
  });
  document.addEventListener('visibilitychange', function () { if (cook && !document.hidden) { if (window.miseCook) window.miseCook.keepAwake(); beat(); } });

  // ---- /plan/{week}/add ----

  var SLOTS = { 1: 'Breakfast', 2: 'Lunch', 3: 'Dinner', 4: 'Snacks', 5: 'Supper' };
  function add(week) {
    var date = query('date') || week, slot = SLOTS[query('slot')] ? query('slot') : '3';
    document.title = 'Add a meal · Mise';
    if (!data.parent) return missing('Only a parent can add to the plan.');
    function option(value, title, sub, name) {
      return '<div class="row oc-add"><span class="mag mag--sm">' + icon(name) + '</span><span class="row__body"><span class="row__title">' + esc(title) + '</span><span class="row__sub">' + esc(sub) + '</span></span>' + act('plan', value, 'Plan', 'btn--secondary btn--sm') + '</div>';
    }
    draw(heading('Add ' + SLOTS[slot].toLowerCase(), calc.dayName(date), '/plan/' + week + '/day/' + date, 'Back to the day') + '<p class="muted">It goes on the plan when you\'re back online.</p>'
      + '<label class="sr-only" for="oc-find">Search</label><input class="input" id="oc-find" type="search" placeholder="Search" autocomplete="off" /><div class="list" id="oc-found">'
      + data.freezer.map(function (b) { return option('f:' + b.id, b.name, 'Freezer · ' + (b.portions === 1 ? '1 portion' : b.portions + ' portions'), 'Freezer'); }).join('')
      + data.recipes.slice().sort(byTitle).map(function (r) { return option('r:' + r.id, r.title, 'Serves ' + r.servings, 'Recipe'); }).join('') + '</div>');
    plan = function (value) {
      var found = value[0] === 'f' ? data.freezer.find(function (b) { return 'f:' + b.id === value; }).name : data.recipes.find(function (r) { return 'r:' + r.id === value; }).title;
      pwa.queue('/plan/' + week + '/entries', [['date', date], ['slot', slot], ['meal', value], ['with', query('with') || ''], ['mode', 'plan']], found, { user: data.user });
      location.href = '/plan/' + week + '/day/' + date;
    };
  }
  var plan = function () { };

  // ---- Back ----

  // pwa.js has sent what was waiting. A cook on this phone carries on; anything else becomes the real page.
  document.addEventListener('mise:back', function (event) {
    if (cook) {
      event.preventDefault();
      back = true;
      if (!cook.sessionId) return;
      var busy = cook.timers.some(function (t) { return state(t, Date.now()) !== 'stopped'; }) || view === 'finish';
      if (busy) { if (view !== 'finish') cookDraw(); } else ACTS.rejoin();
    } else if (sheet) {
      event.preventDefault();
      location.replace(sheetUrl());
    }
  });

  // ---- Go ----

  json('/offline/data').then(function (got) {
    data = got;
    calc.setZone(data.zone);
    var path = location.pathname, m;
    if ((m = /^\/recipes\/([^/]+)\/prep$/.exec(path))) return prep(m[1]);
    if ((m = /^\/cook\/sessions\/([^/]+)/.exec(path))) return shared(m[1]);
    if ((m = /^\/plan\/([^/]+)\/add$/.exec(path))) return add(m[1]);
    if (path === '/cook/offline') {
      cook = cooks()[query('id')] || null;
      if (!cook) return missing('This cook has finished.');
      return show(query('view') || 'step', Number(query('step')) || current());
    }
    home();
  }).catch(function () { missing('Open Mise at home once, signed in, and it saves what you need to cook from.'); });
})();
