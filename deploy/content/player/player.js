/* Kursvia player (docs/specs/player.md). Served from every label's own origin at /_p/launch.html?t=<launch token>.
   nginx and the app have already verified the token before this page was served (CNT-012); here it is only read. */
(function () {
  'use strict';

  var status = document.getElementById('status');
  var frame = document.getElementById('sco');

  function fail(message) {
    status.textContent = message;
    status.hidden = false;
  }

  function readGrant(token) {
    var part = (token || '').split('.')[0];
    if (!part) {
      return null;
    }

    var base64 = part.replace(/-/g, '+').replace(/_/g, '/');
    while (base64.length % 4) {
      base64 += '=';
    }

    try {
      var bytes = Uint8Array.from(atob(base64), function (c) { return c.charCodeAt(0); });
      return JSON.parse(new TextDecoder().decode(bytes));
    } catch (e) {
      return null;
    }
  }

  // The launch path must stay inside the package: no scheme, no host, no leading slash, no "..".
  function isRelativePath(href) {
    if (typeof href !== 'string' || href.length === 0) {
      return false;
    }

    var path = href.split(/[?#]/)[0];
    return !/^[a-z][a-z0-9+.-]*:/i.test(href) && href.indexOf('//') !== 0 && href.charAt(0) !== '/' &&
      path.split('/').indexOf('..') === -1;
  }

  var token = new URLSearchParams(window.location.search).get('t');
  var grant = readGrant(token);
  if (!grant || !isRelativePath(grant.h)) {
    fail('This course link is not valid. Ask whoever shared it for a new one.');
    return;
  }

  document.getElementById('report').href = grant.a + '/report?label=' + encodeURIComponent(grant.l);

  // EMB-004: a random id for this browser, kept in this course origin's storage; session-only when storage is blocked.
  function anonymousLearner() {
    var key = 'kursvia.learner';
    var id = null;
    try {
      id = window.localStorage.getItem(key);
    } catch (e) {
      id = null;
    }

    if (id && /^[A-Za-z0-9_-]{16,64}$/.test(id)) {
      return id;
    }

    var bytes = new Uint8Array(16);
    window.crypto.getRandomValues(bytes);
    id = btoa(String.fromCharCode.apply(null, bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    try {
      window.localStorage.setItem(key, id);
    } catch (e) {
      // Third-party storage may be blocked: progress then lasts for this visit only.
    }

    return id;
  }

  function start() {
    frame.addEventListener('load', function () {
      status.hidden = true;
    });
    frame.src = '/' + grant.h;
  }

  if (grant.m === 'Dispatch') {
    // The real SCORM API lives in the learner's LMS; relay every call to the dispatch stub that framed us (DSP-003).
    // Only to the LMS origin that launched us when Kursvia saw one (DSP-004).
    var relay = new window.CrossFrameAPI(grant.p || '*', window.parent);
    window.API = relay;
    window.API_1484_11 = relay;
    start();
    return;
  }

  // Embed: results go to Kursvia's tracking API (EMB-003); the token proves which embed and label they belong to, and
  // carries the customer's learner value when there is one (EMB-004).
  var tracking = grant.a + '/api/tracking/' + encodeURIComponent(grant.s) + '?t=' + encodeURIComponent(token) +
    (grant.u ? '' : '&learner=' + encodeURIComponent(anonymousLearner()));
  var settings = {
    autocommit: true,
    autocommitSeconds: 30,
    logLevel: 4,
    lmsCommitUrl: tracking
  };
  var api;
  if (grant.v === 'Scorm12') {
    api = new window.Scorm12API(settings);
    window.API = api;
  } else {
    api = new window.Scorm2004API(settings);
    window.API_1484_11 = api;
  }

  // EMB-007: load what this learner saved last time before the course asks for it.
  fetch(tracking, { method: 'GET', mode: 'cors', credentials: 'omit' })
    .then(function (response) { return response.ok ? response.json() : {}; })
    .catch(function () { return {}; })
    .then(function (saved) {
      if (saved && saved.cmi) {
        try {
          api.loadFromJSON(saved.cmi);
        } catch (e) {
          // A saved state the runtime refuses is skipped; the learner starts fresh rather than not at all.
        }
      }

      start();
    });
}());
