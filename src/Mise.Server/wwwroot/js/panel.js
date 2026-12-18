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
//   min and max.
// - In the add-meal panel, choosing a row (input[name=pick]) updates the "Plan …" button from its data-plan, the
//   note (#t-note) from its data-note, the servings placeholder from its data-servings, and the leftovers line from
//   its data-day. All of it is also right without JS after a reload; this only saves one.
// - A click on [data-close-details] (the step timer's "Set timer") closes its <details>. Opening one step's timer
//   (details.rule-picker) closes any other that is open. Without JS the summary opens and closes it.
// - A data-panel link whose fragment fails to load (an error status, or no answer) follows its href instead, so the
//   page it names (the no-JS form of the panel) still opens.
(function () {
  'use strict';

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
    input.value = String(Math.min(max, Math.max(min, current + step)));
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

  document.addEventListener('change', function (event) {
    var input = event.target;
    if (!(input instanceof HTMLInputElement) || !input.form) return;
    var form = input.form;
    if (input.name === 'pick' && input.checked) {
      var button = form.querySelector('[data-plan-button]');
      if (button && input.dataset.plan) button.textContent = input.dataset.plan;
      var note = form.querySelector('#t-note');
      if (note && input.hasAttribute('data-note')) note.value = input.dataset.note;
      var servings = form.querySelector('input[name=servings]');
      if (servings && input.dataset.servings) servings.placeholder = input.dataset.servings;
      leftoversAlert(form);
    } else if (input.name === 'servings') {
      leftoversAlert(form);
    }
  });

  function upgrade() { openIn(panelHost()); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', upgrade);
  else upgrade();
})();
