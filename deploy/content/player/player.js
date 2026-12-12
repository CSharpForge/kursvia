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

  if (grant.m === 'Dispatch') {
    // The real SCORM API lives in the learner's LMS; relay every call to the dispatch stub that framed us (DSP-003).
    var relay = new window.CrossFrameAPI('*', window.parent);
    window.API = relay;
    window.API_1484_11 = relay;
  } else {
    // Embed: results go to Kursvia's tracking API (EMB-003); the token proves which embed and label they belong to.
    var settings = {
      autocommit: true,
      autocommitSeconds: 30,
      logLevel: 4,
      lmsCommitUrl: grant.a + '/api/tracking/' + encodeURIComponent(grant.s) + '?t=' + encodeURIComponent(token)
    };
    if (grant.v === 'Scorm12') {
      window.API = new window.Scorm12API(settings);
    } else {
      window.API_1484_11 = new window.Scorm2004API(settings);
    }
  }

  frame.addEventListener('load', function () {
    status.hidden = true;
  });
  frame.src = '/' + grant.h;
}());
