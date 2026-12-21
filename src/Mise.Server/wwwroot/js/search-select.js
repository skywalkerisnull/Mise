// SearchSelect: the search box inside a drop-down of radio buttons (see Ui/SearchSelect.razor). Delegated from the
// document, so a drop-down swapped in by htmx works too. Without this file it is a plain list of radios.
(function () {
  'use strict';

  var ROOT = '[data-search-select]';

  function rootOf(el) { return el instanceof Element ? el.closest(ROOT) : null; }
  function box(root) { return root.querySelector('input[type=search]'); }
  function options(root) { return Array.prototype.slice.call(root.querySelectorAll('.search-select__option')); }

  // Accents and case don't matter: "creme" finds "Crème brûlée".
  function plain(text) { return text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim(); }

  // Every word typed must be somewhere in the option.
  function filter(root) {
    var words = plain(box(root).value).split(/\s+/).filter(Boolean);
    var shown = 0;
    options(root).forEach(function (option) {
      var text = plain(option.textContent);
      var match = words.every(function (word) { return text.indexOf(word) >= 0; });
      option.hidden = !match;
      if (match) shown++;
    });
    root.querySelector('[data-search-select-none]').hidden = shown > 0;
  }

  function showChoice(root) {
    var checked = root.querySelector('input[type=radio]:checked');
    if (checked) root.querySelector('[data-search-select-value]').textContent = checked.closest('label').textContent.trim();
  }

  function clear(root) {
    box(root).value = '';
    filter(root);
  }

  function close(root) {
    root.open = false;
    clear(root);
    root.querySelector('summary').focus();
  }

  // A reload or the back button can put back a radio without the closed text: match them up.
  window.addEventListener('pageshow', function () { document.querySelectorAll(ROOT).forEach(showChoice); });
  document.addEventListener('mise:page', function () { document.querySelectorAll(ROOT).forEach(showChoice); });

  // toggle doesn't bubble, so listen on the way down. It comes a moment after the list opens, when something may
  // already be typed: the search is cleared on closing, never on opening.
  document.addEventListener('toggle', function (event) {
    var root = event.target;
    if (!(root instanceof Element) || !root.matches(ROOT)) return;
    if (!root.open) { clear(root); return; }
    root.querySelector('[data-search-select-search]').hidden = false;
    filter(root);
    box(root).focus();
  }, true);

  document.addEventListener('input', function (event) {
    var root = rootOf(event.target);
    if (root && event.target.type === 'search') filter(root);
  });

  document.addEventListener('change', function (event) {
    var root = rootOf(event.target);
    if (root && event.target.type === 'radio') showChoice(root);
  });

  document.addEventListener('click', function (event) {
    var root = rootOf(event.target);
    document.querySelectorAll(ROOT + '[open]').forEach(function (other) { if (other !== root) other.open = false; });
    // A tap lands on the label; the arrow keys click the radio itself, and must not close the list.
    if (!root || event.target.matches('input') || !event.target.closest('.search-select__option')) return;
    setTimeout(function () { close(root); }, 0);
  });

  document.addEventListener('keydown', function (event) {
    var root = rootOf(event.target);
    if (!root || !root.open) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      close(root);
    } else if (event.key === 'Enter' && event.target.matches('input')) {
      // Enter picks rather than posting the form around it: the radio in hand, or the first match for a search.
      event.preventDefault();
      if (event.target.type === 'search') {
        var first = event.target.value.trim() ? options(root).find(function (option) { return !option.hidden; }) : null;
        if (!first) return;
        first.querySelector('input').checked = true;
        showChoice(root);
      }
      close(root);
    } else if (event.key === 'ArrowDown' && event.target.type === 'search') {
      var next = options(root).find(function (option) { return !option.hidden; });
      if (!next) return;
      event.preventDefault();
      next.querySelector('input').focus();
    }
  });
})();
