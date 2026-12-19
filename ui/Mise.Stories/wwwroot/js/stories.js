// Keeps the preview on its story: stories render real forms and links, which would otherwise navigate the iframe
// to a 404 or an antiforgery error. Runs in the capture phase, before anything else sees the event.
(function () {
  document.addEventListener('submit', function (e) {
    e.preventDefault();
    console.info('Story: would go to ' + (e.target.action || ''));
  }, true);

  document.addEventListener('click', function (e) {
    var link = e.target instanceof Element ? e.target.closest('a[href]') : null;
    if (!link || !link.closest('.story-theme')) return;
    e.preventDefault();
    console.info('Story: would go to ' + link.href);
  }, true);
})();
