// NAME: Music Player Studio
// AUTHOR: Music Player Studio (Macro Deck plugin)
// DESCRIPTION: Lets the Macro Deck plugin "Music Player Studio" set Spotify's volume and add the playing track
//              to your playlists, free account included. Talks only to ws://127.0.0.1:26560 on this PC.
// VERSION: 3

(function musicPlayerStudio() {
  "use strict";

  if (!window.Spicetify || !Spicetify.Player || !Spicetify.Platform || !Spicetify.Platform.PlaylistAPI) {
    setTimeout(musicPlayerStudio, 300);
    return;
  }

  const VERSION = 3;
  const URLS = ["ws://127.0.0.1:26560/spicetify", "ws://localhost:26560/spicetify"];
  let socket = null;
  let attempt = 0;
  let delay = 1000;
  let lastVolume = null;
  let lastTrack = null;

  function send(message) {
    if (socket && socket.readyState === WebSocket.OPEN) {
      try { socket.send(JSON.stringify(message)); } catch (e) { /* the close handler reconnects */ }
    }
  }

  function volume() {
    const value = Spicetify.Player.getVolume();
    return typeof value === "number" && isFinite(value) ? value : null;
  }

  function track() {
    const data = Spicetify.Player.data || {};
    const item = data.item || data.track;
    if (!item || typeof item.uri !== "string") return null;
    const title = item.name || (item.metadata && item.metadata.title) || "";
    return { uri: item.uri, title: title };
  }

  function sendState() {
    const current = track();
    lastVolume = volume();
    lastTrack = current ? current.uri : null;
    send({ type: "state", volume: lastVolume, track: current });
  }

  function canAdd(item) {
    if (typeof item.canAdd === "boolean") return item.canAdd;
    if (typeof item.isOwnedBySelf === "boolean") return item.isOwnedBySelf || item.isCollaborative === true;
    return true;
  }

  function count(item) {
    const candidates = [item.totalLength, item.length, item.totalItemCount];
    for (const value of candidates) if (typeof value === "number" && isFinite(value)) return value;
    return null;
  }

  function within(promise, ms) {
    return Promise.race([promise, new Promise((_, reject) => setTimeout(() => reject(new Error("timeout")), ms))]);
  }

  function shape(items) {
    return (items || [])
      .filter(item => item && item.type === "playlist" && typeof item.uri === "string" && canAdd(item))
      .map(item => ({ uri: item.uri, name: item.name || "", count: count(item) }));
  }

  // Two sources, as Spotify clients differ: the sidebar's rootlist, then the library. Each is given a few seconds,
  // so the plugin always gets an answer instead of waiting on a call that never returns.
  async function playlists() {
    const errors = [];
    const rootlist = Spicetify.Platform.RootlistAPI;
    if (rootlist && typeof rootlist.getContents === "function") {
      try {
        const root = await within(rootlist.getContents({ flatten: true }), 5000);
        const found = shape(root && root.items);
        if (found.length > 0 || (root && Array.isArray(root.items))) return found;
      } catch (error) { errors.push("rootlist: " + ((error && error.message) || error)); }
    }
    const library = Spicetify.Platform.LibraryAPI;
    if (library && typeof library.getContents === "function") {
      try {
        const contents = await within(library.getContents({ filters: ["Playlists"], offset: 0, limit: 500 }), 5000);
        return shape(contents && contents.items);
      } catch (error) { errors.push("library: " + ((error && error.message) || error)); }
    }
    throw new Error("Could not list the playlists (" + (errors.join("; ") || "no playlist API") + ")");
  }

  async function addToPlaylist(params) {
    if (typeof params.playlist !== "string" || typeof params.track !== "string") throw new Error("Missing playlist or track.");
    try {
      await Spicetify.Platform.PlaylistAPI.add(params.playlist, [params.track], { after: "end" });
    } catch (first) {
      // Older clients name the position differently; a refusal means nothing was added, so trying again is safe.
      await Spicetify.Platform.PlaylistAPI.add(params.playlist, [params.track], { before: "start" });
    }
    return true;
  }

  async function playlistContains(params) {
    if (typeof params.playlist !== "string" || typeof params.track !== "string") throw new Error("Missing playlist or track.");
    const contents = await within(Spicetify.Platform.PlaylistAPI.getContents(params.playlist, { limit: 9999999 }), 8000);
    if (!contents || !Array.isArray(contents.items)) throw new Error("Could not read the playlist.");
    return contents.items.some(item => item && item.uri === params.track);
  }

  const methods = {
    getVolume: async () => volume(),
    setVolume: async params => {
      const value = Math.max(0, Math.min(1, Number(params.value)));
      if (!isFinite(value)) throw new Error("The volume must be a number.");
      await Spicetify.Player.setVolume(value);
      lastVolume = value;
      return value;
    },
    getTrack: async () => track(),
    getPlaylists: playlists,
    playlistContains: playlistContains,
    addToPlaylist: addToPlaylist
  };

  async function handle(raw) {
    let message;
    try { message = JSON.parse(raw); } catch (e) { return; }
    if (!message || typeof message !== "object") return;
    if (message.type === "ping") { send({ type: "pong" }); return; }
    const method = methods[message.method];
    if (!method) { send({ id: message.id, ok: false, error: "Unknown method " + message.method }); return; }
    try {
      const result = await method(message.params || {});
      send({ id: message.id, ok: true, result: result === undefined ? null : result });
    } catch (error) {
      send({ id: message.id, ok: false, error: String((error && error.message) || error) });
    }
  }

  function connect() {
    const url = URLS[attempt % URLS.length];
    attempt++;
    let opened = false;
    try {
      socket = new WebSocket(url);
    } catch (e) {
      retry();
      return;
    }
    socket.onopen = () => {
      opened = true;
      delay = 1000;
      send({ type: "hello", version: VERSION });
      sendState();
    };
    socket.onmessage = event => { handle(event.data); };
    socket.onerror = () => { try { socket.close(); } catch (e) { /* closing anyway */ } };
    socket.onclose = () => {
      socket = null;
      if (opened) attempt = 0;
      retry();
    };
  }

  function retry() {
    setTimeout(connect, delay);
    delay = Math.min(delay * 2, 15000);
  }

  Spicetify.Player.addEventListener("songchange", sendState);
  setInterval(() => {
    const current = track();
    if (volume() !== lastVolume || (current ? current.uri : null) !== lastTrack) sendState();
  }, 1000);

  connect();
})();
