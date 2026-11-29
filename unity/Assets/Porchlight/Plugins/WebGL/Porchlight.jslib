// The browser side of the WebGL build: WebSockets (polled from C#, so no
// callbacks cross into the runtime), the page's URL, storage, downloads and
// sign-out. Platform.cs is the C# half; other platforms use .NET there.
//
// Every pointer from C# is read `>>> 0` (unsigned). The heap may grow to 4 GB
// (webGLMaximumMemorySize), and a pointer past 2 GB arrives here as a negative
// int: HEAPU8.slice(-n) reads from the end of the heap (zeros) and
// HEAPU8.set(m, -n) throws. A long Firefox session's heap got there and every
// message the game sent became zeros: its join ack arrived as 0x00, so the
// server sent it off ("never acked its join") every 30 seconds, and the player
// saw "Lost the game server" over and over.

mergeInto(LibraryManager.library, {
  $PL: {
    sockets: {},
    next: 1,
    str: function (s) {
      if (s === null || s === undefined) return 0;
      var n = lengthBytesUTF8(s) + 1;
      var p = _malloc(n);
      stringToUTF8(s, p, n);
      return p;
    },
  },

  PL_WsOpen__deps: ['$PL'],
  PL_WsOpen: function (urlPtr) {
    var url = UTF8ToString(urlPtr >>> 0);
    var id = PL.next++;
    var s = { queue: [], state: 0, code: 0, reason: '' };
    PL.sockets[id] = s;
    try {
      var ws = new WebSocket(url);
      ws.binaryType = 'arraybuffer';
      s.ws = ws;
      ws.onopen = function () { s.state = 1; };
      ws.onmessage = function (e) {
        if (e.data instanceof ArrayBuffer) s.queue.push(new Uint8Array(e.data));
      };
      ws.onclose = function (e) {
        s.state = 3;
        s.code = e.code;
        s.reason = e.reason || '';
      };
    } catch (err) {
      s.state = 3;
      s.code = 1006;
      s.reason = String(err);
    }
    return id;
  },

  // 0 connecting, 1 open, 3 closed (after its messages have been read).
  PL_WsState__deps: ['$PL'],
  PL_WsState: function (id) {
    var s = PL.sockets[id];
    if (!s) return 3;
    if (s.state === 3 && s.queue.length) return 1;
    return s.state;
  },

  PL_WsCloseCode__deps: ['$PL'],
  PL_WsCloseCode: function (id) {
    var s = PL.sockets[id];
    return s ? s.code : 1006;
  },

  // The next message's length, or -1 when there's none.
  PL_WsPeek__deps: ['$PL'],
  PL_WsPeek: function (id) {
    var s = PL.sockets[id];
    return s && s.queue.length ? s.queue[0].length : -1;
  },

  PL_WsRead__deps: ['$PL'],
  PL_WsRead: function (id, ptr) {
    var s = PL.sockets[id];
    if (!s || !s.queue.length) return 0;
    var m = s.queue.shift();
    HEAPU8.set(m, ptr >>> 0);
    return m.length;
  },

  PL_WsSend__deps: ['$PL'],
  PL_WsSend: function (id, ptr, length) {
    var s = PL.sockets[id];
    if (!s || !s.ws || s.ws.readyState !== 1) return;
    ptr >>>= 0;
    s.ws.send(HEAPU8.slice(ptr, ptr + length));
  },

  PL_WsClose__deps: ['$PL'],
  PL_WsClose: function (id, code) {
    var s = PL.sockets[id];
    if (!s) return;
    try {
      if (s.ws) s.ws.close(code);
    } catch (err) {}
  },

  PL_WsFree__deps: ['$PL'],
  PL_WsFree: function (id) {
    delete PL.sockets[id];
  },

  PL_Location__deps: ['$PL'],
  PL_Location: function () {
    return PL.str(location.href);
  },

  PL_SetHash: function (hashPtr) {
    // replaceState doesn't fire hashchange, so this never loops back into a regenerate.
    history.replaceState(null, '', '#' + UTF8ToString(hashPtr >>> 0));
  },

  PL_ReplaceUrl: function (urlPtr) {
    history.replaceState(null, '', UTF8ToString(urlPtr >>> 0));
  },

  PL_Navigate: function (urlPtr) {
    location.assign(UTF8ToString(urlPtr >>> 0));
  },

  // A page of the site in a new tab (the traffic view), the game left as it is.
  // Called on the frame after the click, still within the click's user
  // activation, so the browser allows it. 1 if it opened.
  PL_OpenTab: function (urlPtr) {
    var w = window.open(UTF8ToString(urlPtr >>> 0), '_blank');
    if (!w) return 0;
    try { w.opener = null; } catch (e) {}
    return 1;
  },

  // Manage Porchlight inside the game: its page in a frame over the game, which carries
  // on underneath. The page asks for it to close (its "Back to the game", or Escape),
  // and the keys go back to the game.
  PL_ShowManage: function (urlPtr) {
    var url = UTF8ToString(urlPtr >>> 0);
    var shown = document.getElementById('pl-manage');
    if (shown) {
      shown.querySelector('iframe').focus();
      return;
    }
    var frame = document.createElement('div');
    frame.id = 'pl-manage';
    frame.style.cssText = 'position:fixed;inset:0;z-index:2147483000;background:#0b0f14;';
    var iframe = document.createElement('iframe');
    iframe.src = url;
    iframe.title = 'Manage Porchlight';
    iframe.style.cssText = 'border:0;width:100%;height:100%;display:block;';
    frame.appendChild(iframe);
    function close(e) {
      if (e.source !== iframe.contentWindow || e.origin !== location.origin) return;
      if (!e.data || e.data.porchlight !== 'manage-close') return;
      window.removeEventListener('message', close);
      frame.remove();
      var canvas = document.querySelector('canvas');
      if (canvas) canvas.focus();
    }
    window.addEventListener('message', close);
    document.body.appendChild(frame);
    iframe.focus();
  },

  PL_PostForm: function (urlPtr) {
    var form = document.createElement('form');
    form.method = 'POST';
    form.action = UTF8ToString(urlPtr >>> 0);
    document.body.append(form);
    form.submit();
  },

  PL_StorageGet__deps: ['$PL'],
  PL_StorageGet: function (session, keyPtr) {
    try {
      var store = session ? sessionStorage : localStorage;
      return PL.str(store.getItem(UTF8ToString(keyPtr >>> 0)));
    } catch (err) {
      return 0;
    }
  },

  PL_StorageSet: function (session, keyPtr, valuePtr) {
    try {
      var store = session ? sessionStorage : localStorage;
      var key = UTF8ToString(keyPtr >>> 0);
      if (valuePtr) store.setItem(key, UTF8ToString(valuePtr >>> 0));
      else store.removeItem(key);
    } catch (err) {}
  },

  PL_Download: function (ptr, length, namePtr, typePtr) {
    ptr >>>= 0;
    var blob = new Blob([HEAPU8.slice(ptr, ptr + length)], { type: UTF8ToString(typePtr >>> 0) });
    var url = URL.createObjectURL(blob);
    var a = document.createElement('a');
    a.href = url;
    a.download = UTF8ToString(namePtr >>> 0);
    a.click();
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
  },

  PL_Dpr: function () {
    return window.devicePixelRatio || 1;
  },

  PL_Hidden: function () {
    return document.visibilityState === 'hidden' ? 1 : 0;
  },

  PL_Confirm: function (textPtr) {
    return window.confirm(UTF8ToString(textPtr >>> 0)) ? 1 : 0;
  },

  PL_Free: function (ptr) {
    _free(ptr);
  },

  PL_SetTitle: function (textPtr) {
    document.title = UTF8ToString(textPtr >>> 0);
  },
});
