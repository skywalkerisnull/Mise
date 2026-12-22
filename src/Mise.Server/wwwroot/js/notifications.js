// The notifications page (/notifications): "Turn on notifications on this phone". Asks to show notifications, subscribes
// through the service worker (sw.js shows what arrives) with the page's VAPID key, and posts the subscription in the
// page's plain form, which comes back saying it's on. Also marks which device in the list is this one, and forgets the
// subscription when this one is removed.
//
// Where the browser has no Push API (an iPhone's Safari until Mise is on the Home Screen) it says how to get it instead.
// Without this file the button stays hidden; the settings form works on its own.
(function () {
  'use strict';

  var ROOT = '#push-this-device';

  function supported() { return 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window; }

  // The VAPID key comes as base64url; PushManager wants its bytes.
  function bytes(base64url) {
    var base64 = (base64url + '==='.slice((base64url.length + 3) % 4)).replace(/-/g, '+').replace(/_/g, '/');
    var raw = atob(base64), out = new Uint8Array(raw.length);
    for (var i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
    return out;
  }

  function say(root, text) { var status = root.querySelector('[data-push-status]'); if (status) status.textContent = text; }

  // "This phone" on the device in the list that this browser's subscription is.
  function mark(subscription) {
    document.querySelectorAll('.push-device').forEach(function (row) {
      var mine = !!subscription && row.getAttribute('data-endpoint') === subscription.endpoint;
      var chip = row.querySelector('[data-this-device]');
      if (chip) chip.hidden = !mine;
      row.toggleAttribute('data-mine', mine);
    });
  }

  function listed(subscription) {
    var found = false;
    document.querySelectorAll('.push-device').forEach(function (row) {
      if (subscription && row.getAttribute('data-endpoint') === subscription.endpoint) found = true;
    });
    return found;
  }

  function post(root, subscription) {
    var form = root.querySelector('[data-push-form]');
    var json = subscription.toJSON();
    form.elements.endpoint.value = json.endpoint;
    form.elements.p256dh.value = json.keys.p256dh;
    form.elements.auth.value = json.keys.auth;
    // A plain post: the page comes back saying it's on (or why not).
    form.submit();
  }

  function subscribe(root, button) {
    button.disabled = true;
    say(root, 'Asking this phone…');
    Notification.requestPermission().then(function (permission) {
      if (permission !== 'granted') {
        button.disabled = false;
        if (permission === 'denied') root.querySelector('[data-push-denied]').hidden = false;
        say(root, 'Notifications weren’t allowed, so nothing will come to this phone.');
        return null;
      }
      return navigator.serviceWorker.ready.then(function (registration) {
        var options = { userVisibleOnly: true, applicationServerKey: bytes(root.getAttribute('data-vapid-key')) };
        return registration.pushManager.subscribe(options).catch(function () {
          // Subscribed before with another key: start again.
          return registration.pushManager.getSubscription().then(function (old) {
            return (old ? old.unsubscribe() : Promise.resolve()).then(function () { return registration.pushManager.subscribe(options); });
          });
        });
      }).then(function (subscription) { post(root, subscription); });
    }).catch(function () {
      button.disabled = false;
      say(root, 'This phone couldn’t be signed up for notifications. Try again in a moment.');
    });
  }

  function setUp() {
    var root = document.querySelector(ROOT);
    if (!root || root.hasAttribute('data-push-ready')) return;
    root.setAttribute('data-push-ready', '');
    var button = root.querySelector('[data-push-subscribe]');

    if (!supported()) {
      root.querySelector('[data-push-unsupported]').hidden = false;
      say(root, 'This browser can’t get notifications from Mise.');
      return;
    }
    if (Notification.permission === 'denied') root.querySelector('[data-push-denied]').hidden = false;

    button.addEventListener('click', function () { subscribe(root, button); });
    navigator.serviceWorker.ready.then(function (registration) { return registration.pushManager.getSubscription(); }).then(function (subscription) {
      mark(subscription);
      var on = subscription && listed(subscription) && Notification.permission === 'granted';
      say(root, on ? 'Notifications are on for this phone.' : 'Notifications are off for this phone.');
      button.textContent = on ? 'Sign this phone up again' : 'Turn on notifications on this phone';
      button.hidden = false;
    }, function () { button.hidden = false; });
    // Until the service worker answers, the button still works (subscribing waits for it).
    setTimeout(function () { button.hidden = false; }, 3000);
  }

  // Removing this phone forgets its subscription too, so it isn't posted again by mistake.
  document.addEventListener('submit', function (event) {
    var form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.hasAttribute('data-push-remove') || !supported()) return;
    var row = form.closest('.push-device');
    if (!row || !row.hasAttribute('data-mine')) return;
    navigator.serviceWorker.ready.then(function (r) { return r.pushManager.getSubscription(); })
      .then(function (s) { if (s) s.unsubscribe(); }).catch(function () { /* nothing to forget */ });
  });

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', setUp);
  else setUp();
  document.addEventListener('mise:page', setUp);
})();
