// The theme switch without a reload: every .theme-switch form is a plain post to /theme (the no-JS path).
// With JavaScript the page switches data-theme and color-scheme at once, updates every switch on the page,
// and saves the cookie with a background post (the server answers 204 when it sees HX-Request).
(function () {
  "use strict";
  var schemes = { light: "light", dark: "dark", auto: "light dark" };

  document.addEventListener("submit", function (event) {
    var form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.classList.contains("theme-switch")) return;
    var button = event.submitter;
    var theme = button && button.name === "theme" ? button.value : null;
    if (!theme || !(theme in schemes)) return;
    event.preventDefault();

    document.documentElement.setAttribute("data-theme", theme);
    var meta = document.querySelector('meta[name="color-scheme"]');
    if (meta) meta.setAttribute("content", schemes[theme]);
    document.querySelectorAll('.theme-switch button[name="theme"]').forEach(function (b) {
      b.setAttribute("aria-checked", b.value === theme ? "true" : "false");
    });

    var body = new FormData(form);
    body.set("theme", theme);
    fetch(form.action, { method: "POST", body: body, credentials: "same-origin", headers: { "HX-Request": "true" } })
      .then(function (response) { if (!response.ok) throw new Error(String(response.status)); })
      .catch(function () {
        // Fall back to the full post so the choice is not lost (submit() sends no submitter, so add the value).
        var input = document.createElement("input");
        input.type = "hidden"; input.name = "theme"; input.value = theme;
        form.appendChild(input);
        form.submit();
      });
  });
})();
