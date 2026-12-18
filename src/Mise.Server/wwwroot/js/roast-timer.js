// Roast timeline: counts down to each step (bench, preheat, into the oven, out to rest, serve) and chimes
// when one starts. The page works without this: it then shows the clock times or offsets only.
(function () {
  "use strict";

  function fmt(ms) {
    var s = Math.max(0, Math.round(ms / 1000));
    var h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), sec = s % 60;
    var mm = (h > 0 && m < 10 ? "0" : "") + m, ss = (sec < 10 ? "0" : "") + sec;
    return (h > 0 ? h + ":" : "") + mm + ":" + ss;
  }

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

  var wakeLock = null;
  function keepAwake() {
    if ("wakeLock" in navigator && !wakeLock) {
      navigator.wakeLock.request("screen").then(function (l) { wakeLock = l; l.addEventListener("release", function () { wakeLock = null; }); }).catch(function () {});
    }
  }

  function init(root) {
    var key = root.getAttribute("data-key");
    var fixed = root.getAttribute("data-oven-in");
    var steps = Array.prototype.slice.call(root.querySelectorAll("[data-offset]"));
    var status = root.querySelector("[data-status]");
    var startBtn = root.querySelector("[data-start]");
    var resetBtn = root.querySelector("[data-reset]");
    var lastIndex = null;

    function ovenIn() {
      var v = fixed || localStorage.getItem(key);
      return v ? new Date(v) : null;
    }

    function tick() {
      var base = ovenIn(), now = new Date();
      if (startBtn) startBtn.hidden = !!fixed || !!base;
      if (resetBtn) resetBtn.hidden = !!fixed || !base;
      if (!base) { if (status) status.textContent = ""; return; }
      keepAwake();
      var current = -1;
      steps.forEach(function (li, i) {
        var start = new Date(base.getTime() + Number(li.getAttribute("data-offset")) * 60000);
        var end = new Date(start.getTime() + Number(li.getAttribute("data-minutes")) * 60000);
        // The clock times are rendered by the server in the household's time zone; only the countdowns change here.
        var left = li.querySelector("[data-left]");
        li.classList.remove("done", "current", "upcoming");
        if (now >= start) current = i;
        if (now >= end && i < steps.length - 1) { li.classList.add("done"); left.textContent = ""; }
        else if (now >= start) { li.classList.add("current"); left.textContent = li.getAttribute("data-minutes") !== "0" ? fmt(end - now) + " left" : ""; }
        else { li.classList.add("upcoming"); left.textContent = "in " + fmt(start - now); }
      });
      if (lastIndex !== null && current > lastIndex) chime();
      lastIndex = current;
      if (status) {
        var next = steps[current + 1];
        status.textContent = next
          ? next.getAttribute("data-label") + " in " + fmt(new Date(base.getTime() + Number(next.getAttribute("data-offset")) * 60000) - now)
          : (current >= 0 ? steps[current].getAttribute("data-label") : "");
      }
    }

    if (startBtn) startBtn.addEventListener("click", function () { localStorage.setItem(key, new Date().toISOString()); lastIndex = null; keepAwake(); tick(); });
    if (resetBtn) resetBtn.addEventListener("click", function () { localStorage.removeItem(key); lastIndex = null; steps.forEach(function (li) { li.classList.remove("done", "current", "upcoming"); li.querySelector("[data-left]").textContent = ""; }); tick(); });
    document.addEventListener("visibilitychange", function () { if (!document.hidden) { wakeLock = null; tick(); } });
    tick();
    setInterval(tick, 1000);
  }

  document.addEventListener("DOMContentLoaded", function () {
    document.querySelectorAll("[data-roast-timer]").forEach(init);
  });
})();
