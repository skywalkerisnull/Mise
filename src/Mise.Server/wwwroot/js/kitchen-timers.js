// Kitchen timers ([data-kt-id] inside a [data-kt-now] region: cook mode's strip and timers column, the Cook tab's
// #kitchen-timers). The page works without this: the server renders each timer's time left when the page loaded and
// "Ends 6:42 pm", and every button is a plain form post. With it:
// - Count down: four times a second, every running timer's .timer__time ("m:ss", or "h:mm:ss" from an hour) and
//   aria-label (data-kt-aria with "{left}" read out) are worked out from its data-kt-end against the server's clock:
//   the region's data-kt-now is the server's time when it rendered, so a phone whose clock is off still agrees.
// - Run out: at zero a timer turns timer--done and its region is re-fetched (a few tries, in case the server is a moment
//   behind), so the server renders the "Pasta is done" alarm with Dismiss and +1 min.
// - Ring: while a done timer shows and the page is visible, cook-sound.js chimes and buzzes, again every 10 seconds, for
//   up to 2 minutes after it ended. The tab's title says "Pasta is done!" (or counts down the soonest timer), so a
//   timer in a background tab is still noticed. The Cook tab's indicator in the tab bar and sidebar follows too.
// - Stay awake: a screen wake lock while any timer is running or ringing.
// - Live: in cook mode, cook-live.js hears timersChanged on the hub and re-fetches #cook-live, which holds the timers.
//   On the Cook tab this connects to /hubs/cook itself, calls WatchKitchen (again on every reconnect) and re-fetches
//   #kitchen-timers from its data-live-url when the stamp it hears is newer than the region's data-kt-stamp.
// - Fail quietly: with no htmx it still counts and rings; with no signalR there are no live updates.
(function () {
  "use strict";

  var sound = window.miseCook || { chime: function () {}, keepAwake: function () {} };
  var REPEAT_MS = 10000, ALARM_FOR_MS = 120000;

  function pad(n) { return (n < 10 ? "0" : "") + n; }
  function countdown(s) {
    s = Math.max(0, s);
    var h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), sec = s % 60;
    return h > 0 ? h + ":" + pad(m) + ":" + pad(sec) : m + ":" + pad(sec);
  }
  function plural(n, word) { return n + " " + word + (n === 1 ? "" : "s"); }
  // As CookText.Spoken: "2 minutes 41 seconds", "45 minutes", "1 hour 1 minute".
  function spoken(s) {
    s = Math.max(0, s);
    var parts = [];
    if (s >= 3600) parts.push(plural(Math.floor(s / 3600), "hour"));
    if (Math.floor(s / 60) % 60 > 0) parts.push(plural(Math.floor(s / 60) % 60, "minute"));
    if (s % 60 > 0 || parts.length === 0) parts.push(plural(s % 60, "second"));
    return parts.join(" ");
  }

  // The server's clock minus this one's, by region: taken when the region is first seen, so each re-fetch resets it.
  function offsetOf(region) {
    if (!region) return 0;
    if (typeof region.__ktOffset !== "number") {
      var serverNow = Number(region.getAttribute("data-kt-now"));
      region.__ktOffset = isNaN(serverNow) || serverNow <= 0 ? 0 : serverNow - Date.now();
    }
    return region.__ktOffset;
  }

  function stampShown() {
    var regions = document.querySelectorAll("[data-kt-stamp]"), max = 0;
    for (var i = 0; i < regions.length; i++) max = Math.max(max, Number(regions[i].getAttribute("data-kt-stamp")) || 0);
    return max;
  }

  // ---- Refresh --------------------------------------------------------------------------------------------------

  var inFlight = false, queued = false, waitingForBlur = false;

  function panel() {
    var p = document.getElementById("kitchen-timers");
    return p && p.getAttribute("data-live-url") ? p : null;
  }

  function typingIn(r) {
    var el = document.activeElement;
    return !!el && r.contains(el) && (el.tagName === "TEXTAREA" || el.tagName === "SELECT" ||
      (el.tagName === "INPUT" && !/^(hidden|checkbox|radio|submit|button)$/i.test(el.type)));
  }

  // Re-fetches whichever region holds the timers: #cook-live through cook-live.js, or the Cook tab's #kitchen-timers.
  function refresh() {
    if (document.getElementById("cook-live")) {
      if (window.miseCookLive) window.miseCookLive.refresh();
      return;
    }
    var p = panel();
    if (!p || !window.htmx) return;
    if (inFlight) { queued = true; return; }
    if (typingIn(p)) {
      if (!waitingForBlur) {
        waitingForBlur = true;
        document.addEventListener("focusout", function again() {
          document.removeEventListener("focusout", again);
          waitingForBlur = false;
          setTimeout(refresh, 0);
        });
      }
      return;
    }
    // An open "Add a timer" stays open through the swap (by its summary's id).
    var open = Array.prototype.map.call(p.querySelectorAll("details[open] > summary[id]"), function (s) { return s.id; });
    inFlight = true;
    function done() {
      inFlight = false;
      open.forEach(function (id) {
        var summary = document.getElementById(id);
        if (summary && summary.parentElement && summary.parentElement.tagName === "DETAILS") summary.parentElement.open = true;
      });
      tick();
      if (queued) { queued = false; refresh(); }
    }
    window.htmx.ajax("GET", p.getAttribute("data-live-url"), { source: p, target: p, swap: "outerHTML" }).then(done, done);
  }

  // ---- Count down, ring, title --------------------------------------------------------------------------------

  var chimedAt = {}, zeroRefreshes = {}, baseTitle = null;

  function ring(id, end, now) {
    if (document.hidden || now - end > ALARM_FOR_MS) return;
    var last = chimedAt[id];
    if (last && now - last < REPEAT_MS) return;
    chimedAt[id] = now;
    sound.chime();
  }

  function names(list) {
    return list.length <= 1 ? list.join("") : list.slice(0, -1).join(", ") + " and " + list[list.length - 1];
  }

  function title(done, soonest) {
    if (baseTitle === null) baseTitle = document.title;
    var text = done.length > 0 ? names(done) + (done.length === 1 ? " is" : " are") + " done! · " + baseTitle
      : soonest ? countdown(soonest.left) + " " + soonest.label + " · " + baseTitle
      : baseTitle;
    if (document.title !== text) document.title = text;
  }

  function tick() {
    var timers = document.querySelectorAll("[data-kt-id][data-kt-state]");
    var seen = {}, done = [], soonest = null, counting = false, running = 0;
    for (var i = 0; i < timers.length; i++) {
      var el = timers[i], id = el.getAttribute("data-kt-id"), state = el.getAttribute("data-kt-state");
      var label = el.getAttribute("data-kt-label") || "Timer";
      var now = Date.now() + offsetOf(el.closest("[data-kt-now]"));
      var end = Number(el.getAttribute("data-kt-end"));
      if (state === "running" && end > 0) {
        var left = Math.ceil((end - now) / 1000), time = el.querySelector(".timer__time");
        if (time && time.textContent !== countdown(left)) time.textContent = countdown(left);
        if (left > 0) {
          counting = true;
          var aria = el.getAttribute("data-kt-aria");
          var spokenLabel = aria && aria.replace("{left}", spoken(left));
          if (spokenLabel && el.getAttribute("aria-label") !== spokenLabel) el.setAttribute("aria-label", spokenLabel);
          if (!seen[id]) {
            running++;
            if (!soonest || left < soonest.left) soonest = { left: left, label: label };
          }
          seen[id] = true;
          continue;
        }
        // It ran out here: show it done, and let the server render the alarm.
        el.setAttribute("data-kt-state", "done");
        el.classList.remove("timer--running");
        el.classList.add("timer--done");
        var run = id + "@" + end;
        zeroRefreshes[run] = (zeroRefreshes[run] || 0) + 1;
        if (zeroRefreshes[run] <= 3) setTimeout(refresh, zeroRefreshes[run] === 1 ? 0 : 1000);
        state = "done";
      }
      if (state === "done" && !seen[id]) {
        done.push(label);
        if (end > 0) ring(id, end, now);
      }
      seen[id] = true;
    }
    title(done, soonest);
    if (document.querySelector("[data-kt-now]")) indicate(done.length, running);
    if (counting || done.length > 0) sound.keepAwake();
  }

  // The Cook tab's indicator in the tab bar and sidebar (MainLayout renders it on load): kept in step on a page that
  // shows the timers, so adding one on the Cook tab shows it at once.
  function indicate(doneCount, runningCount) {
    var links = document.querySelectorAll("nav a[href='/cook']");
    for (var i = 0; i < links.length; i++) {
      var link = links[i], badge = link.querySelector(".count--timer, .count--alarm");
      var n = doneCount > 0 ? doneCount : runningCount;
      if (n === 0) { if (badge) badge.remove(); continue; }
      var cls = doneCount > 0 ? "count count--alarm" : "count count--timer";
      var word = (n === 1 ? " timer" : " timers") + (doneCount > 0 ? " done" : " running");
      var key = cls + n;
      if (badge && badge.getAttribute("data-kt-badge") === key) continue;
      if (!badge) { badge = document.createElement("span"); link.appendChild(badge); }
      badge.className = cls;
      badge.setAttribute("data-kt-badge", key);
      badge.setAttribute("title", n + " kitchen" + word);
      badge.innerHTML = '<span class="sr-only">, </span>' + n + '<span class="sr-only">' + word + "</span>";
    }
  }

  // ---- Connect (the Cook tab; cook mode's connection is cook-live.js's) ------------------------------------------

  function watching(on) {
    if (on) document.documentElement.setAttribute("data-kitchen-watching", "true");
    else document.documentElement.removeAttribute("data-kitchen-watching");
  }

  function connect() {
    if (!window.signalR) return;
    var latest = 0;
    var connection = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/cook")
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .build();
    connection.on("timersChanged", function (stamp) {
      stamp = Number(stamp) || 0;
      if (stamp <= latest) return;
      latest = stamp;
      if (stamp > stampShown()) refresh();
    });
    function watch() {
      return connection.invoke("WatchKitchen").then(function (stamp) {
        watching(true);
        stamp = Number(stamp) || 0;
        if (stamp > latest) latest = stamp;
        if (stamp > stampShown()) refresh();
      }, function () {});
    }
    function start() { connection.start().then(watch, function () { setTimeout(start, 5000); }); }
    connection.onreconnecting(function () { watching(false); });
    connection.onreconnected(watch);
    connection.onclose(function () { watching(false); setTimeout(start, 30000); });
    start();
  }

  document.addEventListener("htmx:afterSwap", function () { tick(); });

  // Once per page, live or swapped in (the Cook tab, from another tab: pwa.js sends mise:page); the SignalR client is loaded
  // first when the page came without it.
  var connected = false;
  function watchIfShown() {
    if (connected || document.getElementById("cook-live") || !panel()) return;
    connected = true;
    var go = function () {
      connect();
      document.addEventListener("visibilitychange", function () { if (!document.hidden) refresh(); });
      window.addEventListener("online", refresh);
    };
    var src = document.getElementById("signalr-src");
    if (window.signalR || !src) { go(); return; }
    var script = document.createElement("script");
    script.src = src.getAttribute("data-src");
    script.onload = go;
    document.head.appendChild(script);
  }

  document.addEventListener("mise:page", function () {
    baseTitle = document.title;
    tick();
    watchIfShown();
  });

  document.addEventListener("DOMContentLoaded", function () {
    baseTitle = document.title;
    tick();
    setInterval(tick, 250);
    watchIfShown();
  });

  window.miseKitchen = { refresh: refresh, tick: tick };
})();
