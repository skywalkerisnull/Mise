// The desktop planning board's drag and drop. Everything here also works without it: each card's menu has
// "Move to…" and each shelf item a "+" that opens the add panel (plain links and form posts).
//
// - Drag a card ([data-entry-id]) onto another cell: posts /plan/entries/{id}/move (no swap: the meal joins the cell).
// - Drag a shelf item ([data-pick]) onto a cell: posts /plan/{week}/entries to plan it there.
// Both fill the hidden form#board-drop (antiforgery token included) and post it with htmx, which swaps #plan. A cell
// being dragged over shows its data-drop-label, also announced through #board-live. Listeners are delegated from
// document, so they survive every swap of #plan.
(function () {
  'use strict';

  var TYPE = 'text/plain';
  var payload = null; // what is being dragged: { id, date, slot } or { pick, kind, note }

  function cellOf(target) {
    return target instanceof Element ? target.closest('.board__cell[data-date][data-slot]') : null;
  }

  function clearDrop() {
    document.querySelectorAll('.board__cell--drop').forEach(function (c) { c.classList.remove('board__cell--drop'); });
  }

  function announce(text) {
    var live = document.getElementById('board-live');
    if (live) live.textContent = text;
  }

  document.addEventListener('dragstart', function (event) {
    var el = event.target instanceof Element ? event.target.closest('[data-entry-id][draggable=true], [data-pick][draggable=true]') : null;
    if (!el || !event.dataTransfer) return;
    if (el.hasAttribute('data-entry-id')) {
      var from = cellOf(el);
      payload = { id: el.getAttribute('data-entry-id'), date: from && from.dataset.date, slot: from && from.dataset.slot };
      el.classList.add('board__card--dragging');
    } else {
      payload = { pick: el.getAttribute('data-pick'), kind: el.getAttribute('data-kind') || '', note: el.getAttribute('data-note') || '' };
    }
    event.dataTransfer.effectAllowed = 'move';
    event.dataTransfer.setData(TYPE, JSON.stringify(payload));
  });

  document.addEventListener('dragend', function (event) {
    if (event.target instanceof Element) event.target.classList.remove('board__card--dragging');
    clearDrop();
    payload = null;
  });

  document.addEventListener('dragover', function (event) {
    var cell = cellOf(event.target);
    if (!cell || !payload) return;
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
    if (!cell.classList.contains('board__cell--drop')) {
      clearDrop();
      cell.classList.add('board__cell--drop');
      announce(cell.dataset.dropLabel || '');
    }
  });

  document.addEventListener('dragleave', function (event) {
    var cell = cellOf(event.target);
    if (cell && !(event.relatedTarget instanceof Node && cell.contains(event.relatedTarget))) {
      cell.classList.remove('board__cell--drop');
    }
  });

  document.addEventListener('drop', function (event) {
    var cell = cellOf(event.target);
    if (!cell) return;
    event.preventDefault();
    clearDrop();
    var data = payload;
    if (!data && event.dataTransfer) {
      try { data = JSON.parse(event.dataTransfer.getData(TYPE)); } catch (e) { data = null; }
    }
    payload = null;
    var form = document.getElementById('board-drop');
    if (!data || !form || !window.htmx) return;
    // Dropping a card back onto its own cell changes nothing.
    if (data.id && data.date === cell.dataset.date && data.slot === cell.dataset.slot) return;

    form.elements.date.value = cell.dataset.date;
    form.elements.slot.value = cell.dataset.slot;
    form.elements.pick.value = data.pick || '';
    form.elements.kind.value = data.kind || '';
    form.elements.note.value = data.note || '';
    var url = data.id
      ? '/plan/entries/' + encodeURIComponent(data.id) + '/move'
      : '/plan/' + encodeURIComponent(form.elements.week.value) + '/entries';
    var values = {};
    new FormData(form).forEach(function (value, key) { values[key] = value; });
    window.htmx.ajax('POST', url, { source: form, values: values, target: '#plan', swap: 'outerHTML' });
  });
})();
