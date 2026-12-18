// The cook screens' shared sound and screen (Call 15): window.miseCook.chime() plays three short beeps (and buzzes a
// phone that can), and window.miseCook.keepAwake() holds a screen wake lock while the page is visible. Used by
// roast-timer.js (the start sheet's timeline) and cook-live.js (cook mode). Both fail quietly: no audio or no wake
// lock leaves the page working, just quieter.
(function () {
  "use strict";

  function chime() {
    try {
      var ctx = new (window.AudioContext || window.webkitAudioContext)();
      [0, 0.35, 0.7].forEach(function (t) {
        var o = ctx.createOscillator(), g = ctx.createGain();
        o.frequency.value = 880;
        g.gain.setValueAtTime(0.25, ctx.currentTime + t);
        g.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + t + 0.3);
        o.connect(g); g.connect(ctx.destination);
        o.start(ctx.currentTime + t); o.stop(ctx.currentTime + t + 0.3);
      });
    } catch (e) { /* no audio: the screen still updates */ }
    if (navigator.vibrate) navigator.vibrate([300, 150, 300]);
  }

  // The browser releases the lock when the page is hidden ("release" clears it here), so a caller asks again on
  // visibilitychange.
  var wakeLock = null;
  function keepAwake() {
    if ("wakeLock" in navigator && !wakeLock) {
      navigator.wakeLock.request("screen").then(function (l) { wakeLock = l; l.addEventListener("release", function () { wakeLock = null; }); }).catch(function () {});
    }
  }

  window.miseCook = { chime: chime, keepAwake: keepAwake };
})();
