// Live cook mode (ADR-0004). The page works without this: every action is a plain form post, and a refresh (or the
// no-JS meta refresh) shows the other cooks' changes. With it:
// - Connect: on a page with #cook-live[data-state=active], connect to the notify-only hub /hubs/cook, Watch the
//   session, and Watch again on every reconnect; Watch answers the session's version, and a page behind it
//   re-fetches. The hub only says "changed(id, version)"; it carries no state.
// - Refresh: a version newer than #cook-live's data-version re-fetches the region from its data-live-url (the
//   viewer's view and step) with htmx, swapping #cook-live in place. At most one request is in flight plus one queued,
//   an answer older than what is on screen is not swapped in, and the address bar is never changed. A page that turns
//   visible again, or a browser that comes back online, re-fetches once, so a phone that slept catches up. While
//   someone is typing in a field inside #cook-live (the add-a-timer form) the re-fetch waits until they leave it. The
//   finish form (form.cook-finish) keeps what this cook has set through a re-fetch: its ticks (Mark as cooked, Freeze),
//   what's being frozen and its note, so another cook's change never puts back a freeze they declined or blanks a note (Call 10/13).
// - Count down: four times a second (so each new second shows within 250 ms), every
//   [data-timer-state=running][data-timer-end] gets its .timer__time ("m:ss", or "h:mm:ss" from an hour) and its
//   aria-label (data-timer-aria with "{left}" read out) from the server's end time, so every screen agrees. At zero it
//   turns timer--done, chimes and re-fetches, so the server renders "Stop alarm". A done timer chimes again every 10
//   seconds while the page is visible, for up to 2 minutes after it ended.
// - Kitchen timers (ADR-0004 D6): #cook-live holds them too, so it also calls WatchKitchen, and a timersChanged stamp newer
//   than the region's data-kt-stamp re-fetches it. kitchen-timers.js counts them down and rings, and asks for a
//   re-fetch (window.miseCookLive.refresh) when one runs out.
// - Stay awake: a screen wake lock while the session is active, asked for again when the page is visible again.
// - Finish: the last step's "Finish" sits where "Next" was, so a press just after it appears (a double tap) is ignored.
// - Finished: once #cook-live says data-state=finished, it stops watching.
// - Fail quietly: with no htmx nothing happens; with no signalR there are countdowns and chimes but no live updates.
(function () {
  "use strict";

  if (!window.htmx) return;
  var sound = window.miseCook || { chime: function () {}, keepAwake: function () {} };

  var REPEAT_MS = 10000, ALARM_FOR_MS = 120000;

  function root() { return document.getElementById("cook-live"); }
  function active(r) { return !!r && r.getAttribute("data-state") === "active"; }
  function versionOf(r) { return r ? Number(r.getAttribute("data-version")) || 0 : 0; }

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

  // ---- Refresh ------------------------------------------------------------------------------------------------

  var inFlight = false, queued = false, waitingForBlur = false, latest = 0;

  function typingIn(r) {
    var el = document.activeElement;
    return !!el && r.contains(el) && (el.tagName === "TEXTAREA" || el.tagName === "SELECT" ||
      (el.tagName === "INPUT" && !/^(hidden|checkbox|radio|submit|button)$/i.test(el.type)));
  }

  // Someone's own action (a claim, a tick, Next) answers with #cook-live too, and its form's target is the region as it
  // was when they pressed. A re-fetch swapped in first would leave that answer nowhere to land (and lose Next's step),
  // so no re-fetch starts, or is swapped in, while an action is out; it is tried again once the action has landed.
  var actions = [], retrying = false;
  function actionOut() {
    actions = actions.filter(function (xhr) { return xhr.readyState !== 4; });
    return actions.length > 0;
  }
  function retryLater() {
    if (retrying) return;
    retrying = true;
    setTimeout(function () { retrying = false; refresh(); }, 250);
  }

  function refresh() {
    var r = root();
    if (!r || !r.getAttribute("data-live-url")) return;
    if (inFlight) { queued = true; return; }
    if (actionOut()) { retryLater(); return; }
    if (typingIn(r)) {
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
    var open = Array.prototype.map.call(r.querySelectorAll("details[open] > summary[id]"), function (s) { return s.id; });
    inFlight = true;
    function done() {
      inFlight = false;
      open.forEach(function (id) {
        var summary = document.getElementById(id);
        if (summary && summary.parentElement && summary.parentElement.tagName === "DETAILS") summary.parentElement.open = true;
      });
      if (queued) { queued = false; refresh(); }
    }
    window.htmx.ajax("GET", r.getAttribute("data-live-url"), { source: r, target: r, swap: "outerHTML" }).then(done, done);
  }

  // The finish form's fields by id, taken just before a re-fetch is swapped in and put back just after.
  var kept = null;
  function keepFinishForm(r) {
    var fields = r.querySelectorAll("form.cook-finish input[id], form.cook-finish textarea[id]");
    if (fields.length === 0) return null;
    var state = {};
    Array.prototype.forEach.call(fields, function (el) { state[el.id] = el.type === "checkbox" ? el.checked : el.value; });
    return state;
  }
  function restoreFinishForm(r, state) {
    Object.keys(state).forEach(function (id) {
      var el = document.getElementById(id);
      if (!el || !r.contains(el) || !el.closest("form.cook-finish")) return;
      if (el.type === "checkbox") el.checked = state[id];
      else el.value = state[id];
    });
  }

  document.addEventListener("htmx:beforeRequest", function (event) {
    var d = event.detail;
    if (d && d.xhr && d.target && d.target.id === "cook-live" && d.elt && d.elt.id !== "cook-live") actions.push(d.xhr);
  });

  document.addEventListener("htmx:beforeSwap", function (event) {
    var d = event.detail;
    if (!d || !d.target || d.target.id !== "cook-live" || !d.xhr) return;
    // A re-fetch that came back while an action is out waits for it (see above).
    if (d.elt && d.elt.id === "cook-live" && actionOut()) { d.shouldSwap = false; retryLater(); return; }
    // An answer older than what is on screen is not swapped in.
    var m = /data-version="(\d+)"/.exec(d.xhr.responseText || "");
    if (m && Number(m[1]) < versionOf(root())) { d.shouldSwap = false; return; }
    if (d.elt && d.elt.id === "cook-live") kept = keepFinishForm(d.target);
  });

  document.addEventListener("htmx:afterSwap", function () {
    var r = root();
    var state = kept;
    kept = null;
    if (!r) return;
    seeFinish();
    if (state) restoreFinishForm(r, state);
    if (!active(r)) { stopWatching(); return; }
    if (versionOf(r) < latest) refresh();
    tick();
  });

  // ---- Finish in one press --------------------------------------------------------------------------------------

  var DOUBLE_TAP_MS = 700, finishShown = !!document.querySelector(".cook-finish-now"), finishSince = 0;
  function seeFinish() {
    var there = !!document.querySelector(".cook-finish-now");
    if (there && !finishShown) finishSince = Date.now();
    finishShown = there;
  }
  document.addEventListener("click", function (event) {
    if (Date.now() - finishSince > DOUBLE_TAP_MS || !event.target.closest || !event.target.closest(".cook-finish-now")) return;
    event.preventDefault();
    event.stopPropagation();
  }, true);

  // ---- Count down and chime -------------------------------------------------------------------------------------

  // chimedAt by timer id; zeroRefreshes by timer id and end, so a timer started again can run out again.
  var chimedAt = {}, zeroRefreshes = {};

  function ring(id, end, now) {
    if (document.hidden || now - end > ALARM_FOR_MS) return;
    var last = chimedAt[id];
    if (last && now - last < REPEAT_MS) return;
    chimedAt[id] = now;
    sound.chime();
  }

  function tick() {
    var now = Date.now(), rang = {};
    var timers = document.querySelectorAll("[data-timer-state][data-timer-end]");
    for (var i = 0; i < timers.length; i++) {
      var el = timers[i], id = el.getAttribute("data-timer-id") || "", end = Date.parse(el.getAttribute("data-timer-end"));
      if (isNaN(end)) continue;
      var state = el.getAttribute("data-timer-state");
      if (state === "running") {
        var left = Math.ceil((end - now) / 1000), time = el.querySelector(".timer__time");
        if (time && time.textContent !== countdown(left)) time.textContent = countdown(left);
        if (left > 0) {
          var aria = el.getAttribute("data-timer-aria");
          var label = aria && aria.replace("{left}", spoken(left));
          if (label && el.getAttribute("aria-label") !== label) el.setAttribute("aria-label", label);
          continue;
        }
        // It ran out here: show it done, chime, and let the server render "Stop alarm" (a few tries, in case the
        // server's clock is a moment behind this one).
        el.setAttribute("data-timer-state", "done");
        el.classList.remove("timer--running");
        el.classList.add("timer--done");
        var run = id + "@" + end;
        if ((zeroRefreshes[run] || 0) < 3) { zeroRefreshes[run] = (zeroRefreshes[run] || 0) + 1; setTimeout(refresh, 0); }
        state = "done";
      }
      if (state === "done" && !rang[id]) { rang[id] = true; ring(id, end, now); }
    }
  }

  window.miseCookLive = { refresh: function () { if (!stopped) refresh(); } };

  // ---- Connect --------------------------------------------------------------------------------------------------

  var connection = null, stopped = false;

  function watching(on) {
    if (on) document.documentElement.setAttribute("data-cook-watching", "true");
    else {
      document.documentElement.removeAttribute("data-cook-watching");
      document.documentElement.removeAttribute("data-kitchen-watching");
    }
  }

  function stopWatching() {
    stopped = true;
    watching(false);
    if (connection) { connection.stop().catch(function () {}); connection = null; }
  }

  function connect(sessionId) {
    if (!window.signalR) return;
    connection = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/cook")
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .build();
    var timersHeard = 0;
    function timersShown() {
      var region = root() && root().querySelector("[data-kt-stamp]");
      return region ? Number(region.getAttribute("data-kt-stamp")) || 0 : 0;
    }
    // A session's timer is announced to the session and to the kitchen, and this page is in both: re-fetch once.
    connection.on("timersChanged", function (stamp) {
      stamp = Number(stamp) || 0;
      if (stamp <= timersHeard) return;
      timersHeard = stamp;
      if (stamp > timersShown()) refresh();
    });
    connection.on("changed", function (id, version) {
      if (id !== sessionId) return;
      version = Number(version) || 0;
      if (version > latest) latest = version;
      if (version > versionOf(root())) refresh();
    });
    function watch() {
      if (!connection) return;
      // Watch answers the version it watches from: a page behind it (a change while loading, or while offline)
      // re-fetches once.
      return connection.invoke("Watch", sessionId).then(function (version) {
        watching(true);
        version = Number(version) || 0;
        if (version > latest) latest = version;
        if (version > versionOf(root())) refresh();
        return connection.invoke("WatchKitchen").then(function (stamp) {
          document.documentElement.setAttribute("data-kitchen-watching", "true");
          stamp = Number(stamp) || 0;
          if (stamp > timersHeard) timersHeard = stamp;
          if (stamp > timersShown()) refresh();
        });
      }).catch(function () {});
    }
    function start() {
      if (stopped || !connection) return;
      connection.start().then(watch, function () { setTimeout(start, 5000); });
    }
    connection.onreconnecting(function () { watching(false); });
    connection.onreconnected(watch);
    // Out of reconnect attempts (a long time offline): keep trying, less often.
    connection.onclose(function () { watching(false); if (!stopped) setTimeout(start, 30000); });
    start();
  }

  document.addEventListener("DOMContentLoaded", function () {
    var r = root();
    if (!active(r)) return;
    latest = versionOf(r);
    connect(r.getAttribute("data-session"));
    sound.keepAwake();
    tick();
    setInterval(tick, 250);
    document.addEventListener("visibilitychange", function () {
      if (document.hidden || stopped) return;
      sound.keepAwake();
      refresh();
    });
    window.addEventListener("online", function () { if (!stopped) refresh(); });
  });
})();
