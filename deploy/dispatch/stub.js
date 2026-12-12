/* Kursvia dispatch stub (docs/specs/dispatch.md). This is the only SCO of a dispatch zip and runs inside the customer's
   LMS. It finds the LMS's SCORM API, asks Kursvia where the course is, frames Kursvia's player there and relays the
   course's SCORM calls to the LMS with scorm-again's CrossFrameLMS, trusting messages from that one origin only. */
(function () {
  'use strict';

  var config = document.getElementById('kursvia').dataset;
  var status = document.getElementById('status');

  function fail(message) {
    status.textContent = message;
  }

  // ADL's API discovery: walk up the parents, then the opener's parents. Other-origin windows throw; skip them.
  function findIn(win, name) {
    var tries = 0;
    try {
      while (win && !win[name] && win.parent && win.parent !== win && tries < 500) {
        win = win.parent;
        tries += 1;
      }

      return win && win[name] ? win[name] : null;
    } catch (e) {
      return null;
    }
  }

  function findApi(name) {
    return findIn(window, name) || (window.opener ? findIn(window.opener, name) : null);
  }

  // The origin Kursvia returns must be <26-character label>.<content domain> on the configured scheme.
  function isLabelOrigin(origin) {
    var prefix = config.scheme + '://';
    if (typeof origin !== 'string' || origin.indexOf(prefix) !== 0) {
      return false;
    }

    var host = origin.slice(prefix.length);
    return /^[a-z2-7]{26}\./.test(host) && host.slice(27) === config.contentDomain;
  }

  var api = findApi(config.version === '1.2' ? 'API' : 'API_1484_11');
  if (!api) {
    fail('This course has to be opened from a learning management system.');
    return;
  }

  fetch(config.app + '/api/dispatches/' + encodeURIComponent(config.dispatch) + '/launch', {
    method: 'GET',
    mode: 'cors',
    credentials: 'omit'
  })
    .then(function (response) {
      return response.json().then(function (body) {
        return { ok: response.ok, body: body || {} };
      });
    })
    .then(function (answer) {
      var launch = answer.body;
      if (!answer.ok || !launch.url || !isLabelOrigin(launch.origin) || launch.url.indexOf(launch.origin + '/') !== 0) {
        fail(launch.error || 'This course could not be started.');
        return;
      }

      new window.CrossFrameLMS(api, launch.origin);

      var frame = document.createElement('iframe');
      frame.id = 'course';
      frame.title = document.title;
      frame.allow = 'fullscreen; autoplay';
      frame.src = launch.url;
      status.remove();
      document.body.appendChild(frame);
    })
    .catch(function () {
      fail('This course is hosted by Kursvia and could not be reached.');
    });
}());
