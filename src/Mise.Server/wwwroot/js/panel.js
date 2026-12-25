// Panels (Overlay Kind=Panel): a bottom sheet on phone, a drawer on desktop. Without JavaScript a panel is a full
// page with the dialog rendered open; this script only upgrades that.
//
// Contract (later screens rely on it):
// - A link with data-panel and hx-get="<fragment>" hx-target="#panel-host" hx-swap="innerHTML" loads a fragment
//   whose root is <dialog class="panel-dialog">. After the swap into #panel-host, the dialog opens with showModal().
// - After a swap into any target marked data-closes-panel (#plan, #places, ...), the panel closes and
//   #panel-host is emptied.
// - A panel rendered open inside #panel-host by a page (the no-JS form) becomes modal on load.
// - Clicks on [data-step] buttons inside .stepper change the sibling input[type=number] by that step, within its
//   min and max. A blank box steps from its placeholder, and a step that lands on the placeholder leaves it blank.
// - In the add-meal panel, choosing a row (input[name=pick]) updates the "Plan …" button from its data-plan, the
//   note (#t-note) from its data-note, the servings placeholder from its data-servings, and the leftovers line from
//   its data-day. Where rows are checkboxes (several can be ticked), the first ticked row drives them; with none
//   ticked the button reads its data-plan-none, with several its data-plan-many ({n} = how many). All of it is also
//   right without JS after a reload; this only saves one.
// - "Which days?" (section.bulk): while two or more rows are ticked the form is marked data-several (CSS hides the
//   day picker and shows why). With one row ticked and more than the opened day and slot ticked under it, the Plan
//   button reads its data-plan-days ("Plan {title} for {count}": "3 nights", or "5 days" when not all dinners).
//   Ticking a recipe chooses cook once or each time from its data-batchable, unless that was already chosen
//   (data-cooking-set, or the person changed it). Without JS the server renders the same after each step.
// - A click on [data-close-details] (the step timer's "Set timer") closes its <details>. Opening one step's timer
//   (details.rule-picker) closes any other that is open. Without JS the summary opens and closes it.
// - A details marked data-keep-open (by id) stays open when htmx swaps its list in again.
// - A form marked data-keep-typing (the start sheet) re-renders whole on each change. If the focused field's value
//   changed while a request was out (typing into the weight just after ticking a box), the re-rendered field gets
//   the typed value back and an input event, so nothing typed is lost and the sheet catches up.
// - A data-panel link whose fragment fails to load (an error status, or no answer) follows its href instead, so the
//   page it names (the no-JS form of the panel) still opens.
(function () {
  'use strict';
  // "Pick one" groups ([data-pick-one]): ticking one unticks the rest, and one always stays ticked. First, so whatever else
  // hears the change (htmx, the sheet) sends the right ticks. Without JavaScript the server takes the one that isn't the usual.
  document.addEventListener('change', function (e) {
    var group = e.target.type === 'checkbox' && e.target.closest('[data-pick-one]');
    if (!group) return;
    group.querySelectorAll('input[type=checkbox]').forEach(function (box) { box.checked = box === e.target; });
  }, true);

  function panelHost() { return document.getElementById('panel-host'); }

  function closePanel() {
    var host = panelHost();
    if (!host) return;
    var dialog = host.querySelector('dialog');
    if (dialog && dialog.open) dialog.close();
    host.innerHTML = '';
  }

  function openIn(host) {
    var dialog = host && host.querySelector('dialog.panel-dialog');
    if (!dialog) return;
    if (dialog.open && !dialog.matches(':modal')) {
      // Re-opened as modal at once; the close event this queues must not remove it (see below).
      dialog.dataset.reopening = 'true';
      dialog.close();
    }
    if (!dialog.open) dialog.showModal();
  }

  document.addEventListener('htmx:afterSwap', function (event) {
    var target = event.detail && event.detail.target;
    if (!target) return;
    if (target.id === 'panel-host') {
      openIn(target);
    } else if (target.hasAttribute && target.hasAttribute('data-closes-panel')) {
      closePanel();
    }
  });

  // A closed panel that was loaded into #panel-host is removed, so its ids never linger.
  document.addEventListener('close', function (event) {
    var dialog = event.target;
    if (dialog instanceof HTMLDialogElement && dialog.dataset.reopening) {
      delete dialog.dataset.reopening;
    } else if (dialog instanceof HTMLDialogElement && dialog.parentElement && dialog.parentElement.id === 'panel-host') {
      dialog.remove();
    }
  }, true);

  document.addEventListener('click', function (event) {
    var button = event.target instanceof Element ? event.target.closest('.stepper [data-step]') : null;
    if (!button) return;
    var input = button.closest('.stepper').querySelector('input[type=number]');
    if (!input) return;
    event.preventDefault();
    var step = parseInt(button.getAttribute('data-step'), 10) || 0;
    var min = input.min === '' ? -Infinity : Number(input.min);
    var max = input.max === '' ? Infinity : Number(input.max);
    var current = Number(input.value === '' ? input.placeholder : input.value);
    if (!isFinite(current)) current = 0;
    var next = String(Math.min(max, Math.max(min, current + step)));
    // A placeholder is what a blank box works out to (servings from who's eating): landing on it leaves the box blank,
    // so a step never turns "follow who's eating" into typed servings by itself.
    input.value = input.placeholder !== '' && next === input.placeholder ? '' : next;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  });

  document.addEventListener('click', function (event) {
    var button = event.target instanceof Element ? event.target.closest('[data-close-details]') : null;
    if (!button) return;
    var details = button.closest('details');
    if (!details) return;
    event.preventDefault();
    details.open = false;
    var summary = details.querySelector('summary');
    if (summary) summary.focus();
  });

  document.addEventListener('toggle', function (event) {
    var details = event.target;
    if (!(details instanceof HTMLDetailsElement) || !details.open || !details.classList.contains('rule-picker')) return;
    document.querySelectorAll('details.rule-picker[open]').forEach(function (other) {
      if (other !== details) other.open = false;
    });
  }, true);

  function followPanelLink(event) {
    var link = event.detail && event.detail.elt;
    if (!(link instanceof HTMLAnchorElement) || !link.hasAttribute('data-panel') || !link.href) return;
    window.location.assign(link.href);
  }
  document.addEventListener('htmx:responseError', followPanelLink);
  document.addEventListener('htmx:sendError', followPanelLink);

  function leftoversAlert(form) {
    var alert = form.querySelector('[data-leftovers-alert] span');
    var picked = form.querySelector('input[name=pick]:checked');
    var servings = form.querySelector('input[name=servings]');
    if (!alert || !picked || !picked.dataset.day) return;
    var n = servings && servings.value !== '' ? servings.value : (servings && servings.placeholder) || '4';
    alert.textContent = picked.dataset.day + ' will cook ' + n + " more so there's enough.";
  }

  function tickedDays(form) {
    var days = [];
    form.querySelectorAll('input[name=days]').forEach(function (d) {
      if (d.type === 'hidden' || d.checked) days.push(d.value);
    });
    return days;
  }

  // The Plan button for one meal on several days; false when it isn't that (the usual text stands).
  function bulkButton(form) {
    var button = form.querySelector('[data-plan-button]');
    var ticked = form.querySelectorAll('input[name=pick]:checked');
    if (!button || !button.dataset.planDays || ticked.length !== 1 || !ticked[0].dataset.title) return false;
    var days = tickedDays(form);
    if (days.length === 0 || (days.length === 1 && days[0] === button.dataset.planOne)) return false;
    var nights = days.every(function (d) { return /:3$/.test(d); });
    var count = days.length + ' ' + (nights ? (days.length === 1 ? 'night' : 'nights') : (days.length === 1 ? 'day' : 'days'));
    button.textContent = button.dataset.planDays.replace('{title}', ticked[0].dataset.title).replace('{count}', count);
    return true;
  }

  function chooseCooking(form, row) {
    var set = form.querySelector('.bulk__cooking');
    if (!set || set.hasAttribute('data-cooking-set') || !row || !row.dataset.batchable) return;
    var radio = set.querySelector('input[name=cooking][value=' + (row.dataset.batchable === 'true' ? 'once' : 'each') + ']');
    if (radio) radio.checked = true;
  }

  document.addEventListener('change', function (event) {
    var input = event.target;
    if (!(input instanceof HTMLInputElement) || !input.form) return;
    var form = input.form;
    if (input.name === 'cooking' && event.isTrusted) {
      var cooking = form.querySelector('.bulk__cooking');
      if (cooking) cooking.setAttribute('data-cooking-set', '');
    }
    if (input.name === 'days') bulkButton(form);
    if (input.name === 'pick' && (input.checked || input.type === 'checkbox')) {
      var ticked = form.querySelectorAll('input[name=pick]:checked');
      var first = ticked.length > 0 ? ticked[0] : null;
      var button = form.querySelector('[data-plan-button]');
      if (button) {
        if (ticked.length > 1 && button.dataset.planMany) button.textContent = button.dataset.planMany.replace('{n}', String(ticked.length));
        else if (first && first.dataset.plan) button.textContent = first.dataset.plan;
        else if (!first && button.dataset.planNone) button.textContent = button.dataset.planNone;
      }
      var note = form.querySelector('#t-note');
      if (note && first && first.hasAttribute('data-note')) note.value = first.dataset.note;
      var servings = form.querySelector('input[name=servings]');
      if (servings && first && first.dataset.servings) servings.placeholder = first.dataset.servings;
      form.toggleAttribute('data-several', ticked.length > 1);
      if (ticked.length === 1) chooseCooking(form, first);
      bulkButton(form);
      leftoversAlert(form);
    } else if (input.name === 'servings') {
      leftoversAlert(form);
    }
  });

  // A details[data-keep-open] (a shopping dish's serves and freezer) stays open when its list is swapped in again.
  var keptOpen = [];
  document.addEventListener('htmx:beforeSwap', function () {
    keptOpen = Array.prototype.map.call(document.querySelectorAll('details[data-keep-open][open]'), function (el) { return el.id; });
  });
  document.addEventListener('htmx:afterSwap', function () {
    keptOpen.forEach(function (id) {
      var el = document.getElementById(id);
      if (el) el.open = true;
    });
  });

  // A data-keep-typing form's text fields as its request went out, so the focused one can be compared on the answer.
  var sent = null;
  var typing = null;
  function keepTypingForm(event) {
    var form = event.detail && event.detail.elt;
    return form && form.matches && form.matches('form[data-keep-typing]') ? form : null;
  }
  document.addEventListener('htmx:beforeRequest', function (event) {
    var form = keepTypingForm(event);
    if (!form) return;
    sent = {};
    form.querySelectorAll('input[id]').forEach(function (input) { sent[input.id] = input.value; });
  });
  document.addEventListener('htmx:beforeSwap', function (event) {
    var form = keepTypingForm(event);
    var active = document.activeElement;
    typing = null;
    if (form && sent && active instanceof HTMLInputElement && form.contains(active) &&
        Object.prototype.hasOwnProperty.call(sent, active.id) && sent[active.id] !== active.value) {
      typing = { id: active.id, value: active.value };
    }
    if (form) sent = null;
  });
  // After settling, when htmx has wired up the new form, so the input event reaches its trigger.
  document.addEventListener('htmx:afterSettle', function () {
    var kept = typing;
    typing = null;
    if (!kept) return;
    var input = document.getElementById(kept.id);
    if (!(input instanceof HTMLInputElement) || input.value === kept.value) return;
    input.value = kept.value;
    input.focus();
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });

  function upgrade() { openIn(panelHost()); }
  // A page swapped in by js/pwa.js may come with its panel open, as a loaded one may.
  document.addEventListener('mise:page', upgrade);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', upgrade);
  else upgrade();
})();
