// The cook's calculators on the phone, for cooking without a connection (ADR-0007): window.miseCalc. A line for line port
// of the server's rules, taking and giving the API's own JSON:
//   plan, needsWeight, donenessError  Cooking/CookPlanner      roast            Cooking/RoastCalculator
//   stepIngredients                   Cooking/StepIngredients  quantity         Recipes/QuantityFormatter
//   rows, scaleText, summary …        Web/CookPlanText         amount, clause … Web/CookText
// The server's is the rule: change both together. CookCalculatorTests asks both the same questions and compares.
(function () {
  'use strict';

  var MINUTE = 60000;
  var PREHEAT = 20;
  var DONENESS = {
    DONENESS_RARE: 'Rare', DONENESS_MEDIUM_RARE: 'Medium rare', DONENESS_MEDIUM: 'Medium', DONENESS_MEDIUM_WELL: 'Medium well',
    DONENESS_WELL_DONE: 'Well done',
  };
  // The order the server lists roast steps that start together in.
  var KINDS = ['BENCH', 'PREHEAT', 'INITIAL', 'ROAST', 'REST', 'SERVE'].map(function (k) { return 'ROAST_STEP_KIND_' + k; });

  // ---- Numbers, as .NET rounds and prints them ----

  function digits(n) { return Number(n.toPrecision(15)); }
  // Positive numbers only: half goes up, which is away from zero.
  function round(n) { return Math.round(n); }
  function evenly(n) {
    var floor = Math.floor(n);
    if (n - floor !== 0.5) return Math.round(n);
    return floor % 2 === 0 ? floor : floor + 1;
  }
  // ToString("0.##"): at most that many decimals.
  function text(n, decimals) {
    var power = Math.pow(10, decimals);
    return String(Math.round(digits(digits(n) * power)) / power);
  }

  function kg(grams) { return text(grams / 1000, 3); }

  var FRACTIONS = [[0.125, '⅛'], [0.25, '¼'], [1 / 3, '⅓'], [0.375, '⅜'], [0.5, '½'], [0.625, '⅝'], [2 / 3, '⅔'], [0.75, '¾'], [0.875, '⅞']];
  function quantity(value) {
    var q = digits(value);
    if (q <= 0) return '';
    if (q >= 10) return String(evenly(q));
    var whole = Math.trunc(q);
    var part = digits(q - whole);
    if (part < 0.02) return String(whole);
    if (part > 0.98) return String(whole + 1);
    for (var i = 0; i < FRACTIONS.length; i++) {
      if (Math.abs(part - FRACTIONS[i][0]) < 0.02) return (whole === 0 ? '' : whole) + FRACTIONS[i][1];
    }
    return String(Number(value.toFixed(2))); // from the number's exact value, as decimal does: 0.025 is a hair over, so 0.03
  }

  function amountOf(value, unit) {
    var u = (unit || '').trim();
    if (u === 'g' && value >= 1000) return text(value / 1000, 1) + ' kg';
    if (u === 'ml' && value >= 1000) return text(value / 1000, 1) + ' L';
    return u ? quantity(value) + ' ' + u : quantity(value);
  }
  function hasQuantity(line) { return typeof line.quantity === 'number'; }
  function amount(line) { return hasQuantity(line) ? amountOf(line.quantity, line.unit) : ''; }
  function scaledFrom(line, scale) {
    return !hasQuantity(line) || scale <= 0 || Math.abs(scale - 1) < 0.0001 ? '' : '×' + text(scale, 2) + ' of ' + amountOf(line.quantity / scale, line.unit);
  }

  // ---- Which step uses which ingredient ----

  var JOINING = { and: 1, the: 1, for: 1, with: 1, plus: 1 };
  function singular(word) {
    if (word.length <= 3 || /sses$/.test(word)) return word;
    if (/ies$/.test(word)) return word.slice(0, -3) + 'y';
    if (/(oes|ches|shes)$/.test(word)) return word.slice(0, -2);
    return /s$/.test(word) && !/(ss|us)$/.test(word) ? word.slice(0, -1) : word;
  }
  function words(name) { return name.toLowerCase().split(/[ \t,()\/\-.;:]+/).filter(Boolean).map(singular); }

  function stepIngredients(ingredients, steps) {
    var stepWords = steps.map(function (step) { return new Set(words(step)); });
    var result = steps.map(function () { return []; });
    ingredients.forEach(function (line, i) {
      var mine = words(line.name).filter(function (w) { return w.length >= 3 && !Object.prototype.hasOwnProperty.call(JOINING, w); });
      var step = stepWords.findIndex(function (set) { return mine.some(function (w) { return set.has(w); }); });
      if (step >= 0) result[step].push(i);
    });
    return result;
  }

  // ---- A roast ----

  function timingFor(profile, doneness) {
    if (!doneness || doneness === 'DONENESS_UNSPECIFIED') return profile.timings[0];
    return profile.timings.find(function (t) { return t.doneness === doneness; });
  }

  function roast(profile, grams, doneness, serve) {
    var timing = timingFor(profile, doneness);
    var minutes = round(timing.minutesPerKg * grams / 1000);
    var oven = profile.initialMinutes + minutes;
    var main = profile.ovenC + '°C';
    var first = /\d{2,3}\s*°C/.exec(profile.initialNote);
    var steps = [];
    function step(kind, label, length, offset) { steps.push({ kind: 'ROAST_STEP_KIND_' + kind, label: label, minutes: length, offsetMinutes: offset }); }
    if (profile.benchMinutes > 0) step('BENCH', 'Out of the fridge onto the bench', profile.benchMinutes, -profile.benchMinutes);
    step('PREHEAT', 'Turn the oven on to ' + (profile.initialMinutes > 0 && first ? first[0].replace(/ /g, '') : main), PREHEAT, -PREHEAT);
    if (profile.initialMinutes > 0) step('INITIAL', profile.initialNote ? 'Into the oven: ' + profile.initialNote : 'Into the oven', profile.initialMinutes, 0);
    step('ROAST', (profile.initialMinutes > 0 ? 'Turn the oven down to ' : 'Into the oven at ') + main, minutes, profile.initialMinutes);
    step('REST', 'Out of the oven when the probe reads ' + timing.targetCoreC + '°C; rest it, loosely covered', profile.restMinutes, oven);
    step('SERVE', 'Carve and serve', 0, oven + profile.restMinutes);
    steps.sort(function (a, b) { return a.offsetMinutes - b.offsetMinutes || KINDS.indexOf(a.kind) - KINDS.indexOf(b.kind); });
    var ovenIn = serve - (oven + profile.restMinutes) * MINUTE;
    steps.forEach(function (s) { s.startTime = iso(ovenIn + s.offsetMinutes * MINUTE); });
    return { profileId: profile.id, weightGrams: grams, doneness: timing.doneness, targetCoreC: timing.targetCoreC, ovenMinutes: oven, steps: steps };
  }

  // ---- The cook plan ----

  function iso(ms) { return new Date(ms).toISOString(); }

  function needsWeight(recipe) {
    return recipe.roastProfileId !== '' || recipe.method.some(function (s) { return s.timing && s.timing.kind === 'STEP_TIMING_KIND_PER_KG'; });
  }

  // input: { recipe, profile, servings (0: the recipe's), grams, doneness, serve or start (ms; neither: now) }
  function plan(input) {
    var servings = input.servings > 0 ? input.servings : input.recipe.servings;
    var scale = input.recipe.servings > 0 && servings > 0 ? servings / input.recipe.servings : 1;
    var grams = needsWeight(input.recipe) ? input.grams || 0 : 0;
    var p;
    if (input.serve) p = build(input, servings, scale, grams, input.serve);
    else {
      var start = input.start || Date.now();
      var trial = build(input, servings, scale, grams, start);
      p = build(input, servings, scale, grams, start + Date.parse(trial.serveTime) - Date.parse(trial.startTime));
    }
    return heat(p, p.roast && input.recipe.roastProfileId !== '' && input.profile ? [{ roast: p.roast, profile: input.profile, dish: input.recipe.title, announced: true }] : [], input.recipe.title);
  }

  // ---- Pick from these (IngredientPicking) ----
  function same(a, b) { return a.trim().toLowerCase() === b.trim().toLowerCase(); }
  function usesLine(line, lines, picks) {
    if (line.pickGroup && line.pickOne) {
      var group = lines.filter(function (l) { return l.pickGroup && same(l.pickGroup, line.pickGroup); });
      var usual = group.find(function (l) { return l.pickedByDefault; }) || group[0];
      var other = picks && group.find(function (l) { return !same(l.name, usual.name) && picks.names.some(function (n) { return same(n, l.name); }); });
      return line === (other || usual);
    }
    return !line.pickGroup || (picks ? picks.names.some(function (n) { return same(n, line.name); }) : !!line.pickedByDefault);
  }
  function used(lines, picks) { return lines.filter(function (l) { return usesLine(l, lines, picks); }); }

  // ---- The oven and the air fryer (CookPlanner.Heat) ----
  var APPLIANCES = ['APPLIANCE_OVEN', 'APPLIANCE_AIR_FRYER'];
  function heatUp(appliance) { return appliance === 'APPLIANCE_AIR_FRYER' ? 3 : PREHEAT; }
  function initialCelsius(profile) { var m = /(\d{2,3})\s*°C/.exec(profile.initialNote); return m ? Number(m[1]) : profile.ovenC; }
  // roasts: [{ roast, profile, dish, announced }]: each roast in the plan; announced is the plan's own, whose timeline says it all.
  function heat(p, roasts, title) {
    var uses = [], changes = [], clashes = [];
    roasts.forEach(function (r) {
      r.roast.steps.forEach(function (s) {
        if ((s.kind !== 'ROAST_STEP_KIND_INITIAL' && s.kind !== 'ROAST_STEP_KIND_ROAST') || !s.startTime) return;
        var from = Date.parse(s.startTime);
        uses.push({ appliance: 'APPLIANCE_OVEN', celsius: s.kind === 'ROAST_STEP_KIND_INITIAL' ? initialCelsius(r.profile) : r.profile.ovenC, from: from, to: from + s.minutes * MINUTE, dish: r.dish, announced: r.announced });
      });
    });
    p.steps.forEach(function (s) {
      if (s.appliance === 'APPLIANCE_UNSPECIFIED' || s.minutes <= 0) return;
      var dish = s.dish || title;
      if (s.timing && s.timing.kind === 'STEP_TIMING_KIND_ROAST_GUIDE' && roasts.some(function (r) { return r.dish === dish; })) return;
      var from = Date.parse(s.startTime);
      uses.push({ appliance: s.appliance, celsius: s.celsius, from: from, to: from + s.minutes * MINUTE, dish: dish, announced: false });
    });
    APPLIANCES.forEach(function (appliance) {
      var mine = uses.map(function (u, i) { return [u, i]; }).filter(function (x) { return x[0].appliance === appliance; })
        .sort(function (a, b) { return a[0].from - b[0].from || a[1] - b[1]; }).map(function (x) { return x[0]; });
      if (!mine.length) return;
      var setting = 0, setBy = '', started = [];
      mine.forEach(function (u) {
        if (u.celsius > 0 && u.celsius !== setting) {
          var other = started.find(function (o) { return o.to > u.from && o.celsius > 0 && o.celsius !== u.celsius; });
          if (other) clashes.push({ appliance: appliance, dish: u.dish, celsius: u.celsius, withDish: other.dish, withCelsius: other.celsius, time: iso(u.from) });
          else {
            if (!u.announced) changes.push({ appliance: appliance, celsius: u.celsius, fromCelsius: setting, time: iso(setting === 0 ? u.from - heatUp(appliance) * MINUTE : u.from), dish: u.dish });
            setting = u.celsius;
            setBy = u.dish;
          }
        }
        started.push(u);
      });
      if (setting > 0 && mine.some(function (u) { return !u.announced; })) changes.push({ appliance: appliance, celsius: 0, fromCelsius: setting, time: iso(Math.max.apply(null, mine.map(function (u) { return u.to; }))), dish: setBy });
    });
    p.heat = changes.map(function (h, i) { return [h, i]; }).sort(function (a, b) { return Date.parse(a[0].time) - Date.parse(b[0].time) || a[1] - b[1]; }).map(function (x) { return x[0]; });
    p.clashes = clashes;
    return p;
  }
  function heatTitle(h) {
    var name = h.appliance === 'APPLIANCE_AIR_FRYER' ? 'air fryer' : 'oven';
    if (h.celsius === 0) return 'Turn the ' + name + ' off';
    if (h.fromCelsius === 0) return 'Turn the ' + name + ' on to ' + h.celsius + ' °C';
    return 'Turn the ' + name + ' ' + (h.celsius > h.fromCelsius ? 'up' : 'down') + ' to ' + h.celsius + ' °C';
  }
  function heatSub(h) { return h.celsius === 0 ? '' : h.fromCelsius === 0 ? h.dish + ' · ' + heatUp(h.appliance) + ' min to heat' : h.dish; }
  function clashText(c) {
    return c.dish + ' wants the ' + (c.appliance === 'APPLIANCE_AIR_FRYER' ? 'air fryer' : 'oven') + ' at ' + c.celsius + ' °C at ' + clock(Date.parse(c.time)) + ', while ' + c.withDish + ' has it at ' + c.withCelsius + ' °C.';
  }

  // A meal of several recipes ready together (CookPlanner.Together): the main's input and each dish's.
  function together(main, dishes) {
    if (dishes.length === 0) return plan(main);
    var inputs = [main].concat(dishes), start = main.start || Date.now();
    function with_(input, serve, from) { return Object.assign({}, input, { serve: serve, start: from }); }
    var serve = main.serve || Math.max.apply(null, inputs.map(function (i) { return Date.parse(plan(with_(i, null, start)).serveTime); }));
    var plans = inputs.map(function (i) { return plan(with_(i, serve, null)); });
    var firsts = [], ingredients = [], steps = [], next = plans.map(function () { return 0; });
    plans.forEach(function (p) { firsts.push(ingredients.length); ingredients = ingredients.concat(p.ingredients); });
    for (;;) {
      var d = -1;
      plans.forEach(function (p, i) {
        if (next[i] < p.steps.length && (d < 0 || Date.parse(p.steps[next[i]].startTime) < Date.parse(plans[d].steps[next[d]].startTime))) d = i;
      });
      if (d < 0) break;
      var step = plans[d].steps[next[d]++], first = firsts[d];
      steps.push(Object.assign({}, step, { number: steps.length + 1, dish: inputs[d].recipe.title, ingredientIndexes: step.ingredientIndexes.map(function (x) { return x + first; }) }));
    }
    var begins = Math.min.apply(null, plans.map(function (p) { return Date.parse(p.startTime); }));
    // The main's roast has its own timeline; a dish's roast says so through heat changes.
    var roasts = [];
    plans.forEach(function (p, i) { if (p.roast && inputs[i].recipe.roastProfileId !== '' && inputs[i].profile) roasts.push({ roast: p.roast, profile: inputs[i].profile, dish: inputs[i].recipe.title, announced: i === 0 }); });
    return heat(Object.assign({}, plans[0], {
      steps: steps, ingredients: ingredients, startTime: iso(begins), totalMinutes: round((serve - begins) / MINUTE),
      dishes: plans.map(function (p, i) { return { recipeId: p.recipeId, title: inputs[i].recipe.title, servings: p.servings, scale: p.scale, ingredientCount: p.ingredients.length }; }),
    }), roasts, main.recipe.title);
  }
  function scaleOf(p, index) {
    var dish = (p.dishes || []).find(function (d) { index -= d.ingredientCount; return index < 0; });
    return dish ? dish.scale : p.scale;
  }

  function build(input, servings, scale, grams, serve) {
    var recipe = input.recipe;
    var profile = recipe.roastProfileId ? input.profile : null;
    var meat = profile ? roast(profile, grams, input.doneness, serve) : null;
    var steps = recipe.method.map(function (s, i) { return time(i + 1, s, profile, meat, grams); });

    var cursor = serve, starts = [], i;
    for (i = steps.length - 1; i >= 0; i--) {
      if (steps[i].pinned !== null) {
        starts[i] = steps[i].pinned;
        if (starts[i] < cursor) cursor = starts[i];
      } else {
        cursor -= steps[i].step.minutes * MINUTE;
        starts[i] = cursor;
      }
    }

    var begins = serve, firstTimed = steps.length;
    for (i = steps.length - 1; i >= 0; i--) {
      if (steps[i].pinned === null && steps[i].step.minutes <= 0) continue;
      firstTimed = i;
      begins = Math.min(begins, starts[i]);
    }
    if (meat) meat.steps.forEach(function (s) { begins = Math.min(begins, Date.parse(s.startTime)); });
    var work = Math.max(0, recipe.prepMinutes) + Math.max(0, recipe.cookMinutes);
    if (work * MINUTE > serve - begins) begins = serve - work * MINUTE;
    for (i = 0; i < firstTimed; i++) starts[i] = begins;

    var lines = used(recipe.ingredients, input.picks);
    var uses = stepIngredients(lines, recipe.method.map(function (s) { return s.text; }));
    return {
      recipeId: recipe.id, servings: servings, scale: scale,
      ingredients: lines.map(function (line) {
        return hasQuantity(line) ? Object.assign({}, line, { quantity: round(line.quantity * scale * 10000) / 10000 }) : line;
      }),
      steps: steps.map(function (s, n) { return Object.assign(s.step, { startTime: iso(starts[n]), ingredientIndexes: uses[n] }); }),
      roast: meat, startTime: iso(begins), serveTime: iso(serve), totalMinutes: round((serve - begins) / MINUTE),
      weightGrams: grams, doneness: meat ? meat.doneness : 'DONENESS_UNSPECIFIED',
    };
  }

  function time(number, source, profile, meat, grams) {
    var timing = source.timing || { kind: 'STEP_TIMING_KIND_NONE', minutes: 0, minutesPerKg: 0, plusMinutes: 0, roastStage: 'ROAST_STAGE_UNSPECIFIED' };
    var step = { number: number, text: source.text, timing: timing, minutes: 0, timingNote: '', appliance: source.appliance || 'APPLIANCE_UNSPECIFIED', celsius: source.celsius || 0 };
    var pinned = null;
    function at() {
      for (var k = 0; k < arguments.length; k++) {
        var kind = 'ROAST_STEP_KIND_' + arguments[k];
        var found = meat.steps.find(function (s) { return s.kind === kind; });
        if (found) return Date.parse(found.startTime);
      }
      return null;
    }
    if (timing.kind === 'STEP_TIMING_KIND_FIXED') {
      step.minutes = timing.minutes;
    } else if (timing.kind === 'STEP_TIMING_KIND_PER_KG') {
      step.minutes = round(timing.minutesPerKg * grams / 1000 + timing.plusMinutes);
      step.timingNote = perKgNote(timing.minutesPerKg, grams, timing.plusMinutes);
    } else if (timing.kind === 'STEP_TIMING_KIND_ROAST_GUIDE' && profile && meat) {
      if (timing.roastStage === 'ROAST_STAGE_BENCH') {
        step.minutes = profile.benchMinutes;
        pinned = at('BENCH', 'INITIAL', 'ROAST');
      } else if (timing.roastStage === 'ROAST_STAGE_REST') {
        step.minutes = profile.restMinutes;
        pinned = at('REST');
      } else {
        step.minutes = meat.ovenMinutes;
        pinned = at('INITIAL', 'ROAST');
        step.timingNote = perKgNote(timingFor(profile, meat.doneness).minutesPerKg, grams, profile.initialMinutes);
      }
    }
    return { step: step, pinned: pinned };
  }

  function perKgNote(perKg, grams, plus) {
    return text(perKg, 2) + ' min per kg × ' + kg(grams) + ' kg' + (plus > 0 ? ' + ' + plus + ' min' : '');
  }

  // ---- The words ----

  function duration(minutes) {
    if (minutes <= 0) return '';
    if (minutes < 60) return minutes + ' min';
    return Math.floor(minutes / 60) + ' h' + (minutes % 60 === 0 ? '' : ' ' + (minutes % 60) + ' min');
  }

  var zone = 'Australia/Brisbane';
  function local(ms) {
    var parts = {};
    new Intl.DateTimeFormat('en-AU', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
      .formatToParts(new Date(ms)).forEach(function (p) { parts[p.type] = p.value; });
    return { date: parts.year + '-' + parts.month + '-' + parts.day, hour: +parts.hour, minute: +parts.minute };
  }
  function clock(ms) {
    var t = local(ms);
    return (t.hour % 12 || 12) + ':' + String(t.minute).padStart(2, '0') + (t.hour < 12 ? ' am' : ' pm');
  }
  function addDays(date, days) { return new Date(Date.parse(date + 'T00:00:00Z') + days * 86400000).toISOString().slice(0, 10); }
  function dayName(date, short) {
    return new Intl.DateTimeFormat('en-AU', { timeZone: 'UTC', weekday: short ? 'short' : 'long', day: 'numeric' }).format(new Date(date + 'T00:00:00Z')).replace(',', '');
  }
  // That clock time on that date, in the household's zone.
  function at(date, hhmm) {
    var guess = Date.parse(date + 'T' + hhmm + ':00Z');
    var seen = local(guess);
    return guess - (Date.parse(seen.date + 'T' + String(seen.hour).padStart(2, '0') + ':' + String(seen.minute).padStart(2, '0') + ':00Z') - guess);
  }

  function scaleText(p) { return p.dishes && p.dishes.length ? p.dishes.length + ' dishes, ready together' : Math.abs(p.scale - 1) < 0.0001 || p.scale <= 0 ? 'Ingredients as written' : 'Ingredients scaled ×' + text(p.scale, 2); }

  function summary(p, now) {
    var serve = Date.parse(p.serveTime), date = local(serve).date, today = local(now).date;
    var day = date === today ? '' : date === addDays(today, 1) ? ' tomorrow' : ' ' + dayName(date);
    return 'Start ' + clock(Date.parse(p.startTime)) + ' · eat ' + clock(serve) + day;
  }

  function lateWarning(p, now) {
    return Date.parse(p.startTime) < now - MINUTE ? 'Too late to eat at ' + clock(Date.parse(p.serveTime)) + ': it needs ' + duration(p.totalMinutes) + '.' : null;
  }

  function firstHeat(profile) {
    var m = /(\d{2,3})\s*°\s*C/.exec(profile.initialNote);
    return (m ? m[1] : profile.ovenC) + ' °C';
  }
  function firstSub(profile, minutes) {
    var note = profile.initialNote.trim(), lead = /^\s*(\d{2,3})\s*°\s*C\s*/.exec(note);
    if (!note) return duration(minutes);
    if (!lead) return duration(minutes) + ' · ' + note;
    var rest = note.slice(lead[0].length).trim();
    return duration(minutes) + (rest ? ' ' + rest : '');
  }

  // The timeline: [{ start (ms), minutes, time, title, sub }]
  function rows(p, profile) {
    var out = [], guide = p.roast && profile;
    function row(start, title, sub, minutes) { out.push({ start: start, minutes: minutes, time: clock(start), title: title, sub: sub }); }
    if (guide) {
      var perKg = text(timingFor(profile, p.roast.doneness).minutesPerKg, 2);
      p.roast.steps.forEach(function (s) {
        var start = Date.parse(s.startTime), two = profile.initialMinutes > 0, oven = profile.ovenC + ' °C';
        switch (s.kind) {
          case 'ROAST_STEP_KIND_BENCH': row(start, 'Out of the fridge', 'Bench ' + s.minutes + ' min, covered', s.minutes); break;
          case 'ROAST_STEP_KIND_PREHEAT': row(start, 'Turn the oven on to ' + (two ? firstHeat(profile) : oven), s.minutes + ' min to heat', s.minutes); break;
          case 'ROAST_STEP_KIND_INITIAL': row(start, 'Into the oven at ' + firstHeat(profile), firstSub(profile, s.minutes), s.minutes); break;
          case 'ROAST_STEP_KIND_ROAST': row(start, (two ? 'Turn down to ' : 'Into the oven at ') + oven, duration(s.minutes) + ' (' + perKg + ' min per kg × ' + kg(p.weightGrams) + ' kg)', s.minutes); break;
          case 'ROAST_STEP_KIND_REST': row(start, 'Out to rest', 'Probe ' + p.roast.targetCoreC + ' °C in the centre', s.minutes); break;
          case 'ROAST_STEP_KIND_SERVE': row(start, 'Carve and serve', profile.restMinutes > 0 ? 'Rest ' + profile.restMinutes + ' min under foil' : '', 0); break;
        }
      });
    } else {
      row(Date.parse(p.startTime), 'Start', p.steps.length ? p.steps[0].text : '', 0);
    }
    (p.heat || []).forEach(function (h) { row(Date.parse(h.time), heatTitle(h), heatSub(h), 0); });
    p.steps.forEach(function (s) {
      if (s.minutes <= 0 || (guide && s.timing && s.timing.kind === 'STEP_TIMING_KIND_ROAST_GUIDE')) return;
      row(Date.parse(s.startTime), s.text, (s.dish ? s.dish + ' · ' : '') + (s.timingNote || duration(s.minutes)), s.minutes);
    });
    if (!guide) row(Date.parse(p.serveTime), 'Serve', '', 0);
    return out.map(function (r, i) { return [r, i]; }).sort(function (a, b) { return a[0].start - b[0].start || a[1] - b[1]; }).map(function (x) { return x[0]; });
  }

  function donenessHint(profile, doneness) {
    var t = timingFor(profile, doneness) || profile.timings[0];
    return t ? 'Probe ' + t.targetCoreC + ' °C in the centre for ' + DONENESS[t.doneness].toLowerCase() : '';
  }
  function defaultDoneness(profile) {
    return ['DONENESS_MEDIUM_RARE', 'DONENESS_MEDIUM'].find(function (d) { return profile.timings.some(function (t) { return t.doneness === d; }); })
      || (profile.timings[0] || {}).doneness || 'DONENESS_UNSPECIFIED';
  }

  // "2.6", "2,6 kg" → 2600; null outside 100 g to 15 kg.
  function grams(typed) {
    var t = typed.trim().replace(/kg$/i, '').trim().replace(',', '.');
    var g = /^[\d.]+$/.test(t) ? round(Number(t) * 1000) : NaN;
    return g >= 100 && g <= 15000 ? g : null;
  }

  // What these people's portions add up to; the recipe's own with nobody.
  function servingsFor(people, recipeServings) {
    var total = people.reduce(function (sum, p) { return digits(sum + p.portion); }, 0);
    return total > 0 ? Math.ceil(total) : Math.max(recipeServings, 1);
  }

  function clause(step) {
    var t = (step || '').trim(), cut = t.length;
    [',', ' and ', '.'].forEach(function (mark) { var i = t.indexOf(mark); if (i > 0 && i < cut) cut = i; });
    t = t.slice(0, cut).trim();
    if (t.length <= 32) return t;
    var head = t.slice(0, 31), space = head.lastIndexOf(' ');
    return (space > 0 ? head.slice(0, space) : head).trimEnd() + '…';
  }

  function countdown(seconds) {
    var s = Math.max(0, seconds), two = function (n) { return String(n).padStart(2, '0'); };
    return s >= 3600 ? Math.floor(s / 3600) + ':' + two(Math.floor(s / 60) % 60) + ':' + two(s % 60) : Math.floor(s / 60) + ':' + two(s % 60);
  }

  window.miseCalc = {
    plan: plan, together: together, clashText: clashText, usesLine: usesLine, scaleOf: scaleOf, roast: roast, needsWeight: needsWeight, stepIngredients: stepIngredients, quantity: quantity, amount: amount, scaledFrom: scaledFrom,
    duration: duration, clock: clock, local: local, addDays: addDays, dayName: dayName, at: at, scaleText: scaleText, summary: summary,
    lateWarning: lateWarning, rows: rows, donenessHint: donenessHint, defaultDoneness: defaultDoneness, donenessName: function (d) { return DONENESS[d] || ''; },
    grams: grams, kg: kg, servingsFor: servingsFor, clause: clause, countdown: countdown, setZone: function (z) { zone = z; },
  };
})();
