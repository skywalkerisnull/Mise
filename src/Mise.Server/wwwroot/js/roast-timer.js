// Cook timeline ([data-cook-timeline]): counts down to the next row of the timeline (roast stages and timed steps),
// moves the done and "Next" marks along the rows, chimes when a row starts and keeps the screen awake. The page
// works without this: the server renders the clock times, the next row and "in 13 min" for the moment it was loaded.
(function () {
  "use strict";

  var CHECK = '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="3" ' +
    'stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false" class="icon"><path d="M5 12l5 5 9-10"/></svg>';

  function fmt(ms) {
    var s = Math.max(0, Math.ceil(ms / 1000));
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

  function text(el, value) { if (el && el.textContent !== value) el.textContent = value; }

  // The row's trailing mark: a "Done" check, the "Next" chip, or nothing.
  function mark(li, kind) {
    var old = li.querySelector(":scope > .check, :scope > .chip");
    var now = old ? (old.classList.contains("check") ? "done" : "next") : "";
    if (now === kind) return;
    if (old) old.remove();
    if (kind === "done") {
      var check = document.createElement("span");
      check.className = "check check--on"; check.setAttribute("role", "img"); check.setAttribute("aria-label", "Done");
      check.innerHTML = CHECK;
      li.appendChild(check);
    } else if (kind === "next") {
      var chip = document.createElement("span");
      chip.className = "chip chip--accent"; chip.textContent = "Next";
      li.appendChild(chip);
    }
  }

  function init(timer) {
    var scope = timer.closest(".cook-view") || document;
    var rows = Array.prototype.slice.call(scope.querySelectorAll("li[data-start]")).map(function (li) {
      var start = new Date(li.getAttribute("data-start")).getTime();
      var time = li.querySelector(".cook-timeline__time"), title = li.querySelector(".row__title"), sub = li.querySelector(".row__sub");
      return {
        li: li, start: start, end: start + Number(li.getAttribute("data-minutes") || 0) * 60000,
        time: time ? time.textContent.trim() : "", title: title ? title.textContent.trim() : "", sub: sub ? sub.textContent.trim() : ""
      };
    });
    if (rows.length === 0) return;
    var lastNext = null;

    function tick() {
      var now = Date.now();
      var next = -1;
      for (var i = 0; i < rows.length; i++) { if (rows[i].start > now) { next = i; break; } }

      rows.forEach(function (r, i) {
        var done = i !== next && r.end <= now;
        r.li.classList.toggle("row--done", done);
        r.li.classList.toggle("row--selected", i === next);
        mark(r.li, done ? "done" : i === next ? "next" : "");
      });

      if (next >= 0) {
        var row = rows[next];
        timer.classList.add("timer--running"); timer.classList.remove("timer--done");
        text(timer.querySelector("[data-next-label]"), "Next, at " + row.time);
        text(timer.querySelector("[data-next-title]"), row.title);
        text(timer.querySelector("[data-next-left]"), fmt(row.start - now));
        text(timer.querySelector("[data-next-sub]"), row.sub);
        keepAwake();
      } else {
        timer.classList.remove("timer--running"); timer.classList.add("timer--done");
        ["[data-next-label]", "[data-next-left]", "[data-next-sub]"].forEach(function (s) { var el = timer.querySelector(s); if (el) el.remove(); });
        text(timer.querySelector("[data-next-title]"), "Time to eat.");
      }

      // A row has started since the last tick: chime (not on the first tick, so opening the page is quiet).
      if (lastNext !== null && next !== lastNext) chime();
      lastNext = next;
    }

    document.addEventListener("visibilitychange", function () { if (!document.hidden) { wakeLock = null; tick(); } });
    tick();
    setInterval(tick, 1000);
  }

  document.addEventListener("DOMContentLoaded", function () {
    document.querySelectorAll("[data-cook-timeline]").forEach(init);
  });
})();
