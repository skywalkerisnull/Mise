// A failed htmx request (an error status, or no answer at all) shows the error toast (#error-toast, rendered hidden by
// MainLayout as a popover) instead of failing silently: "Couldn't reach Mise. Your changes weren't saved. Check the
// Wi-Fi, then try again." Without JavaScript the same failure is a form post that gets the error page.
//
// - Not for a data-panel link: panel.js follows its href instead, and that page shows any error itself.
// - Not for live cook mode's background re-fetch of #cook-live: it tries again by itself.
// - The toast goes after 8 seconds, on a tap, or once a later request succeeds.
(function () {
  'use strict';

  var SHOWN_FOR = 8000;
  var timer = null;

  function toast() { return document.getElementById('error-toast'); }

  function isOpen(el) {
    return typeof el.showPopover === 'function' ? el.matches(':popover-open') : !el.hidden;
  }

  function hide() {
    var el = toast();
    clearTimeout(timer);
    if (!el || !isOpen(el)) return;
    if (typeof el.hidePopover === 'function') el.hidePopover(); else el.hidden = true;
  }

  function show() {
    var el = toast();
    if (!el) return;
    if (typeof el.showPopover === 'function') {
      // Shown again so it is the top of the top layer: over a sheet opened since.
      if (el.matches(':popover-open')) el.hidePopover();
      el.showPopover();
    } else {
      el.hidden = false;
    }
    // Re-set the text so the status role announces it again.
    var text = el.lastElementChild;
    if (text) { var message = text.textContent; text.textContent = ''; text.textContent = message; }
    clearTimeout(timer);
    timer = setTimeout(hide, SHOWN_FOR);
  }

  function failed(event) {
    var detail = event.detail || {};
    var elt = detail.elt;
    if (elt instanceof HTMLAnchorElement && elt.hasAttribute('data-panel') && elt.href) return;
    // A tab that didn't come: pwa.js loads it the ordinary way.
    if (detail.boosted) return;
    var verb = detail.requestConfig && detail.requestConfig.verb;
    if (elt instanceof Element && elt.id === 'cook-live' && String(verb).toLowerCase() === 'get') return;
    show();
  }

  document.addEventListener('htmx:responseError', failed);
  document.addEventListener('htmx:sendError', failed);
  document.addEventListener('htmx:afterRequest', function (event) {
    if (event.detail && event.detail.successful) hide();
  });
  document.addEventListener('click', function (event) {
    if (event.target instanceof Element && event.target.closest('#error-toast')) hide();
  });
})();
