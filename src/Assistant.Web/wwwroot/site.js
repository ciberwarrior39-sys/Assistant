// Everything here is an extra: the pages work the same without it.
(function () {
  "use strict";
  var calm = matchMedia("(prefers-reduced-motion: reduce)").matches;

  // The language chosen by hand is remembered for the start page.
  document.querySelectorAll("a[data-lang]").forEach(function (link) {
    link.addEventListener("click", function () {
      try { localStorage.setItem("lang", link.getAttribute("data-lang")); } catch (e) {}
    });
  });

  // As in the app, the eyes follow the pointer.
  var blobs = document.querySelectorAll(".blob:not(.sleepy)");
  if (!calm) window.addEventListener("pointermove", function (ev) {
    blobs.forEach(function (blob) {
      var box = blob.getBoundingClientRect();
      var x = ev.clientX - (box.left + box.width / 2), y = ev.clientY - (box.top + box.height * 0.43);
      var reach = 4 / Math.max(Math.hypot(x, y), box.width / 4 || 1);
      blob.style.setProperty("--look-x", (x * reach).toFixed(2) + "px");
      blob.style.setProperty("--look-y", (y * reach).toFixed(2) + "px");
    });
  });

  // Home: a problem's button gets its answer in the bubble. Without this it opens the problem's page.
  var ask = document.querySelector("[data-ask]");
  if (ask) {
    var question = ask.querySelector("[data-question]"), asked = question.textContent;
    var choices = ask.querySelector(".choices"), answer = ask.querySelector(".answer");
    var giant = document.querySelector(".giant"), last = null, timer = 0;
    var mood = function (name) { giant.classList.remove("thinking", "found"); if (name) giant.classList.add(name); };
    choices.addEventListener("click", function (ev) {
      var choice = ev.target.closest("a.choice");
      if (!choice || ev.ctrlKey || ev.metaKey || ev.shiftKey) return;
      ev.preventDefault();
      last = choice;
      question.textContent = choice.textContent;
      choices.hidden = true;
      mood("thinking");
      timer = setTimeout(function () {
        answer.querySelector("[data-short]").textContent = choice.getAttribute("data-short");
        answer.querySelector("[data-more]").href = choice.href;
        answer.hidden = false;
        answer.querySelector("[data-more]").focus({ preventScroll: true });
        mood("found");
      }, calm ? 0 : 700);
    });
    ask.querySelector("[data-back]").addEventListener("click", function () {
      clearTimeout(timer);
      answer.hidden = true;
      choices.hidden = false;
      question.textContent = asked;
      mood("");
      if (last) last.focus({ preventScroll: true });
    });
  }

  // Help: the typed code narrows the two lists; Enter opens it.
  var lookup = document.querySelector("[data-lookup]");
  if (lookup) {
    var box = lookup.querySelector("input"), none = document.querySelector("[data-none]");
    var codes = document.querySelectorAll("[data-keys]");
    // "0x0000007E", "7e" and "0x1000007E" (the same stop) all become "7E"; a stop name gets its underscores.
    var plain = function (text) {
      // Pasted with words around it, or with a Cyrillic "х".
      text = text.replace(/[хХ]/g, "x").replace(/^.*?\b(0x[0-9a-f]+).*$/i, "$1");
      return text.trim().toUpperCase().replace(/\s+/g, "_").replace(/^0X/, "").replace(/^1(?=000[0-9A-F]{4}$)/, "").replace(/^0+/, "");
    };
    var narrow = function () {
      var typed = plain(box.value), exact = null, shown = [];
      codes.forEach(function (item) {
        var keys = item.getAttribute("data-keys").split(" ");
        if (keys.indexOf(typed) >= 0) exact = item;
        item.hidden = !keys.some(function (key) {
          return key.indexOf(typed) === 0 || (typed.length > 3 && key.indexOf("_") >= 0 && key.indexOf(typed) >= 0);
        });
        if (!item.hidden) shown.push(item);
      });
      document.querySelectorAll("[data-codes]").forEach(function (list) { list.hidden = !list.querySelector("[data-keys]:not([hidden])"); });
      none.hidden = shown.length > 0;
      return exact || (typed.length > 3 && shown.length === 1 ? shown[0] : null);
    };
    box.addEventListener("input", narrow);
    lookup.addEventListener("submit", function (ev) {
      ev.preventDefault();
      var found = narrow();
      if (found) location.href = found.querySelector("a").href;
    });
    lookup.hidden = false;
    narrow();
  }

  // The newest version, from GitHub's public release list.
  var version = document.querySelectorAll("[data-version]");
  if (version.length) fetch("https://api.github.com/repos/ciberwarrior39-sys/Assistant/releases/latest")
    .then(function (response) { return response.ok ? response.json() : null; })
    .then(function (release) {
      if (!release || !release.tag_name) return;
      version.forEach(function (place) {
        place.querySelector("span").textContent = String(release.tag_name).replace(/^v/i, "");
        place.hidden = false;
      });
    })
    .catch(function () {});

  // Download page: the installer's size and how often it was downloaded (updates fetch other files, so they don't count).
  var facts = document.querySelector("[data-facts]");
  if (facts) fetch("https://api.github.com/repos/ciberwarrior39-sys/Assistant/releases?per_page=100")
    .then(function (response) { return response.ok ? response.json() : null; })
    .then(function (releases) {
      if (!releases || !releases.length) return;
      var installer = function (release) {
        return (release.assets || []).find(function (a) { return /Setup\.exe$/i.test(a.name); });
      };
      var show = function (selector, number) {
        var place = facts.querySelector(selector);
        place.querySelector("span").textContent = number.toLocaleString(document.documentElement.lang);
        place.hidden = false;
      };
      var latest = releases.find(function (r) { return !r.draft && !r.prerelease; });
      var setup = latest && installer(latest);
      if (setup) show("[data-size]", Math.round(setup.size / 1048576));
      var total = releases.reduce(function (sum, r) { var a = installer(r); return sum + (a ? a.download_count : 0); }, 0);
      if (total > 1) show("[data-total]", total);
    })
    .catch(function () {});

  // Public reviews: giscus (GitHub) is loaded only after a click.
  var reviews = document.querySelector("[data-reviews]");
  if (reviews) {
    var button = reviews.querySelector("button");
    reviews.hidden = false;
    button.addEventListener("click", function () {
      button.hidden = true;
      var script = document.createElement("script");
      script.src = "https://giscus.app/client.js";
      script.async = true;
      script.crossOrigin = "anonymous";
      var settings = {
        "repo": "ciberwarrior39-sys/Assistant", "repo-id": "R_kgDOVKo7xA", "category": "Reviews", "category-id": "DIC_kwDOVKo7xM4DJXfF",
        "mapping": "specific", "term": "Reviews", "strict": "1", "reactions-enabled": "1", "emit-metadata": "0",
        "input-position": "top", "theme": "preferred_color_scheme", "lang": document.documentElement.lang, "loading": "lazy"
      };
      Object.keys(settings).forEach(function (key) { script.setAttribute("data-" + key, settings[key]); });
      script.onerror = function () { reviews.lastElementChild.textContent = reviews.getAttribute("data-failed"); };
      reviews.insertBefore(script, reviews.lastElementChild);
      reviews.tabIndex = -1;
      reviews.focus();
    });
  }
})();
