// "Find on Coles" opens the shop in a tab of its own; this page goes to the form (data-then), ready for what's found when they
// come back. "Paste the address" (data-paste) fills a field from the clipboard. Without JavaScript: the Link button, and a paste.
(function () {
  'use strict';
  document.addEventListener('click', function (event) {
    if (!(event.target instanceof Element)) return;
    var find = event.target.closest('a[data-then]');
    if (find && !event.defaultPrevented && event.button === 0 && !(event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)) {
      // After the browser has opened the tab.
      setTimeout(function () { location.assign(find.getAttribute('data-then')); }, 0);
      return;
    }
    var paste = event.target.closest('[data-paste]');
    if (!paste) return;
    var field = document.querySelector(paste.getAttribute('data-paste'));
    navigator.clipboard.readText().then(function (text) {
      var address = /https?:\/\/[^\s<>]+/i.exec(text);
      field.value = address ? address[0] : text.trim();
      field.dispatchEvent(new Event('input', { bubbles: true }));
    }).catch(function () { /* not allowed: they can still paste it themselves */ }).then(function () { field.focus(); });
  });
  // A product with no photo leaves a gap, not a broken picture. (Error events don't bubble, so catch them on the way down.)
  document.addEventListener('error', function (event) {
    if (event.target instanceof Element && event.target.matches('.product-row__photo')) event.target.style.visibility = 'hidden';
  }, true);
  function setUp() {
    if (!navigator.clipboard || !navigator.clipboard.readText) return;
    document.querySelectorAll('[data-paste][hidden]').forEach(function (button) { button.hidden = false; });
  }
  document.addEventListener('mise:page', setUp);
  setUp();
})();
