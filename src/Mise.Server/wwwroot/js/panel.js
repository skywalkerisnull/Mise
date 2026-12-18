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
    if (dialog.open && !dialog.matches(':modal')) dialog.close();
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
    if (dialog instanceof HTMLDialogElement && dialog.parentElement && dialog.parentElement.id === 'panel-host') {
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

  function upgrade() { openIn(panelHost()); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', upgrade);
  else upgrade();
})();
