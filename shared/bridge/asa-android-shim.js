/* Android adapter: gives the shared shell the same window.external contract
 * that Photino gives it on desktop. Injected by the Android host before the
 * shell script runs. The native side is a WebMessageListener named AsaNative
 * (main frame of the app origin only; sandboxed app iframes cannot reach it). */
(function () {
  'use strict';
  if (window.__asaShimInstalled || !window.AsaNative) return;
  window.__asaShimInstalled = true;
  var receiver = null, queue = [];
  function deliver(raw) { if (receiver) { try { receiver(raw); } catch (e) { console.error(e); } } else queue.push(raw); }
  window.AsaNative.onmessage = function (ev) { deliver(typeof ev.data === 'string' ? ev.data : JSON.stringify(ev.data)); };
  var bridge = {
    sendMessage: function (raw) { window.AsaNative.postMessage(String(raw)); },
    receiveMessage: function (fn) { receiver = fn; queue.splice(0).forEach(deliver); }
  };
  try { Object.defineProperty(window, 'external', { value: bridge, configurable: true }); }
  catch (e) { window.external = bridge; }
  window.asaHost = { kind: 'android', bridgeVersion: 1 };

  function start() {
    window.AsaNative.postMessage(JSON.stringify({ type: '__shimReady', requestId: 'shim' }));
    if (document.getElementById('asaNativeFab')) return;
    var b = document.createElement('button');
    b.id = 'asaNativeFab'; b.textContent = '\u2699 Device';
    b.setAttribute('data-no-i18n', '');
    b.style.cssText = 'position:fixed;left:10px;bottom:10px;z-index:2147483000;padding:6px 10px;border-radius:14px;border:0;background:rgba(0,0,0,.55);color:#fff;font:12px sans-serif;opacity:.75';
    b.onclick = function () { window.AsaNative.postMessage(JSON.stringify({ type: 'nativeSettings', requestId: 'fab' })); };
    document.body.appendChild(b);
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
