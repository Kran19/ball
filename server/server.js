'use strict';

const http = require('http');
const os = require('os');
const crypto = require('crypto');
const { WebSocketServer } = require('ws');
const {
  createInitialMatchState,
  applyAuthoritativeShot,
  serializeMatchState,
} = require('./bowlingRules');

const HOST = process.env.HOST || '0.0.0.0';
const PORT = Number(process.env.PORT) || 8080;
const RECONNECT_GRACE_MS = Number(process.env.RECONNECT_GRACE_MS) || 20000;
const WAITING_ROOM_TTL_MS = Number(process.env.WAITING_ROOM_TTL_MS) || 10 * 60 * 1000;
const ALLOWED_ORIGINS = (process.env.ALLOWED_ORIGINS || '')
  .split(',')
  .map((s) => s.trim())
  .filter(Boolean);

const rooms = new Map(); // code -> Room

function log(level, event, details = {}) {
  const ts = new Date().toISOString();
  const payload = Object.keys(details).length ? ` ${JSON.stringify(details)}` : '';
  console.log(`[${ts}] [${level}] ${event}${payload}`);
}

function sanitizeName(raw, fallback) {
  const s = String(raw || '').trim().replace(/[\r\n\t]/g, ' ');
  if (!s) return fallback;
  return s.slice(0, 20);
}

function newRoomCode() {
  const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ'; // Excludes confusing I and O
  let code;
  let attempts = 0;
  do {
    code = '';
    for (let i = 0; i < 4; i++) {
      code += alphabet[crypto.randomInt(0, alphabet.length)];
    }
    attempts++;
  } while (rooms.has(code) && attempts < 1000);
  return code;
}

function newToken() {
  return crypto.randomBytes(12).toString('hex');
}

function sendJson(ws, obj) {
  if (ws && ws.readyState === 1) {
    ws.send(JSON.stringify(obj));
  }
}

function broadcastRoom(room, obj) {
  for (let i = 0; i < 2; i++) {
    const slot = room.players[i];
    if (slot && slot.ws && slot.ws.readyState === 1) {
      slot.ws.send(JSON.stringify(obj));
    }
  }
}

function clearSlotTimer(slot) {
  if (slot && slot.disconnectTimer) {
    clearTimeout(slot.disconnectTimer);
    slot.disconnectTimer = null;
  }
}

function destroyRoom(room, reason) {
  if (!room || !rooms.has(room.code)) return;
  for (let i = 0; i < 2; i++) {
    const slot = room.players[i];
    if (!slot) continue;
    clearSlotTimer(slot);
    if (slot.ws) {
      slot.ws.room = null;
      slot.ws.seat = -1;
    }
  }
  rooms.delete(room.code);
  log('INFO', 'room_destroyed', { room: room.code, reason });
}

function detachPlayer(ws, explicitLeave) {
  const room = ws.room;
  const seat = ws.seat;
  if (!room || (seat !== 0 && seat !== 1)) return;

  const slot = room.players[seat];
  if (!slot || slot.ws !== ws) return;

  ws.room = null;
  ws.seat = -1;
  slot.ws = null;
  slot.connected = false;
  clearSlotTimer(slot);

  const peerSeat = 1 - seat;
  const peerSlot = room.players[peerSeat];

  // If guest never joined yet, or player explicitly chose Leave, or match already ended -> close room cleanly
  if (explicitLeave || !room.started || (room.state && room.state.matchOver) || !peerSlot) {
    if (peerSlot && peerSlot.ws) {
      sendJson(peerSlot.ws, {
        t: 'peer_left',
        reason: explicitLeave ? 'left' : 'closed',
        oppName: slot.name,
      });
    }
    destroyRoom(room, explicitLeave ? 'explicit_leave' : 'unstarted_or_ended');
    return;
  }

  // If BOTH players are now disconnected, keep brief window or tear down once both expire
  if (peerSlot.connected && peerSlot.ws) {
    sendJson(peerSlot.ws, {
      t: 'peer_disconnected',
      graceMs: RECONNECT_GRACE_MS,
      oppName: slot.name,
    });
  }

  log('INFO', 'player_disconnected_grace', {
    room: room.code,
    seat,
    graceMs: RECONNECT_GRACE_MS,
  });

  slot.disconnectTimer = setTimeout(() => {
    slot.disconnectTimer = null;
    if (!rooms.has(room.code)) return;
    if (slot.connected) return;

    log('INFO', 'player_reconnect_timeout', { room: room.code, seat });
    if (peerSlot && peerSlot.connected && peerSlot.ws) {
      sendJson(peerSlot.ws, {
        t: 'peer_left',
        reason: 'timeout',
        oppName: slot.name,
      });
    }
    destroyRoom(room, 'reconnect_timeout');
  }, RECONNECT_GRACE_MS);
}

// ==================== HTTP + HEALTH CHECK ====================

const server = http.createServer((req, res) => {
  const urlPath = (req.url || '/').split('?')[0];

  if (urlPath === '/health' || urlPath === '/') {
    const body = JSON.stringify({
      ok: true,
      service: 'playzo-bowling-multiplayer',
      activeRooms: rooms.size,
      connectedClients: wss ? wss.clients.size : 0,
      uptimeSec: Math.round(process.uptime()),
    });
    res.writeHead(200, {
      'Content-Type': 'application/json',
      'Cache-Control': 'no-store',
    });
    res.end(body);
    return;
  }

  res.writeHead(404, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify({ ok: false, error: 'Not found' }));
});

// ==================== WEBSOCKET SERVER ====================

const wss = new WebSocketServer({
  noServer: true,
  maxPayload: 8192,
});

server.on('upgrade', (req, socket, head) => {
  const urlPath = (req.url || '/').split('?')[0];
  if (urlPath !== '/' && urlPath !== '/ws') {
    socket.write('HTTP/1.1 404 Not Found\r\n\r\n');
    socket.destroy();
    return;
  }

  if (ALLOWED_ORIGINS.length > 0 && req.headers.origin) {
    if (!ALLOWED_ORIGINS.includes(req.headers.origin)) {
      log('WARN', 'origin_rejected', { origin: req.headers.origin, ip: req.socket.remoteAddress });
      socket.write('HTTP/1.1 403 Forbidden\r\n\r\n');
      socket.destroy();
      return;
    }
  }

  wss.handleUpgrade(req, socket, head, (ws) => {
    wss.emit('connection', ws, req);
  });
});

wss.on('connection', (ws, req) => {
  ws.isAlive = true;
  ws.room = null;
  ws.seat = -1;
  ws.remoteIp = req.headers['x-forwarded-for'] || req.socket.remoteAddress || 'unknown';

  log('INFO', 'ws_connected', { ip: ws.remoteIp });

  sendJson(ws, { t: 'connected', serverTime: Date.now() });

  ws.on('pong', () => {
    ws.isAlive = true;
  });

  ws.on('message', (data, isBinary) => {
    if (!isBinary) {
      let msg;
      try {
        msg = JSON.parse(data.toString('utf8'));
      } catch {
        sendJson(ws, { t: 'error', code: 'BAD_JSON', err: 'Malformed JSON message' });
        return;
      }

      handleControlMessage(ws, msg);
      return;
    }

    // Binary packet relay (20 Hz ball+pin snapshots, chat/emoji fallback)
    const room = ws.room;
    if (!room || !room.started || (ws.seat !== 0 && ws.seat !== 1)) return;
    const msgType = data.length > 0 ? data[0] : 0;

    // Only the active thrower may stream binary snapshots (type 3)
    if (msgType === 3 && room.state && ws.seat !== room.state.activeSeat) {
      return;
    }

    const peerSlot = room.players[1 - ws.seat];
    if (peerSlot && peerSlot.connected && peerSlot.ws && peerSlot.ws.readyState === 1) {
      peerSlot.ws.send(data, { binary: true });
    }
  });

  ws.on('close', (code) => {
    log('INFO', 'ws_closed', { ip: ws.remoteIp, code, room: ws.room ? ws.room.code : null, seat: ws.seat });
    detachPlayer(ws, false);
  });

  ws.on('error', (err) => {
    log('WARN', 'ws_error', { ip: ws.remoteIp, message: err.message });
    detachPlayer(ws, false);
  });
});

function handleControlMessage(ws, msg) {
  if (!msg || typeof msg.t !== 'string') return;

  switch (msg.t) {
    case 'ping_check': {
      sendJson(ws, { t: 'pong_check', serverTime: Date.now() });
      return;
    }

    case 'create': {
      if (ws.room) {
        sendJson(ws, { t: 'error', code: 'ALREADY_IN_ROOM', err: 'Already in a room' });
        return;
      }
      const matchFrames = Number(msg.matchFrames) === 5 ? 5 : 10;
      const hostName = sanitizeName(msg.name, 'Player 1');
      const code = newRoomCode();
      const token = newToken();

      const room = {
        code,
        matchFrames,
        createdAt: Date.now(),
        started: false,
        state: null,
        players: [
          { seat: 0, name: hostName, token, ws, connected: true, disconnectTimer: null },
          null,
        ],
      };

      rooms.set(code, room);
      ws.room = room;
      ws.seat = 0;

      log('INFO', 'room_created', { room: code, host: hostName, matchFrames, ip: ws.remoteIp });

      sendJson(ws, {
        t: 'created',
        room: code,
        seat: 0,
        token,
        matchFrames,
      });
      return;
    }

    case 'join': {
      if (ws.room) {
        sendJson(ws, { t: 'error', code: 'ALREADY_IN_ROOM', err: 'Already in a room' });
        return;
      }

      const code = String(msg.room || '').trim().toUpperCase();
      if (!/^[A-Z]{4}$/.test(code)) {
        sendJson(ws, { t: 'error', code: 'INVALID_CODE', err: 'Enter a valid 4-letter room code' });
        return;
      }

      const room = rooms.get(code);
      if (!room) {
        sendJson(ws, { t: 'error', code: 'ROOM_NOT_FOUND', err: `Room "${code}" not found` });
        return;
      }
      if (room.players[1] !== null) {
        sendJson(ws, { t: 'error', code: 'ROOM_FULL', err: `Room "${code}" is full` });
        return;
      }
      if (!room.players[0] || !room.players[0].connected) {
        destroyRoom(room, 'host_gone');
        sendJson(ws, { t: 'error', code: 'ROOM_NOT_FOUND', err: `Room "${code}" is no longer available` });
        return;
      }

      const guestName = sanitizeName(msg.name, 'Player 2');
      const token = newToken();
      room.players[1] = { seat: 1, name: guestName, token, ws, connected: true, disconnectTimer: null };
      ws.room = room;
      ws.seat = 1;
      room.started = true;
      room.state = createInitialMatchState(room.matchFrames, room.players[0].name, guestName);

      const snapshot = serializeMatchState(room.state);

      log('INFO', 'room_joined', {
        room: code,
        host: room.players[0].name,
        guest: guestName,
        matchFrames: room.matchFrames,
      });

      sendJson(ws, {
        t: 'joined',
        room: code,
        seat: 1,
        token,
        matchFrames: room.matchFrames,
        oppName: room.players[0].name,
      });

      sendJson(room.players[0].ws, {
        t: 'peer_joined',
        room: code,
        oppName: guestName,
      });

      // Authoritative match start broadcast ONLY once both seats are connected & ready
      broadcastRoom(room, {
        t: 'match_start',
        room: code,
        state: snapshot,
      });
      return;
    }

    case 'rejoin': {
      const code = String(msg.room || '').trim().toUpperCase();
      const token = String(msg.token || '').trim();
      const room = rooms.get(code);
      if (!room || !room.started || !room.state) {
        sendJson(ws, { t: 'error', code: 'REJOIN_EXPIRED', err: 'Match no longer exists' });
        return;
      }

      const slot = room.players.find((p) => p && p.token === token);
      if (!slot) {
        sendJson(ws, { t: 'error', code: 'REJOIN_DENIED', err: 'Invalid reconnect session' });
        return;
      }

      // Close stale socket if still dangling
      if (slot.ws && slot.ws !== ws) {
        try {
          slot.ws.room = null;
          slot.ws.seat = -1;
          slot.ws.terminate();
        } catch {
          // ignore
        }
      }

      clearSlotTimer(slot);
      slot.ws = ws;
      slot.connected = true;
      ws.room = room;
      ws.seat = slot.seat;

      // If the active bowler dropped mid-roll before shot_result arrived, unlock their throw cleanly
      if (room.state.phase === 'BALL_ROLLING' && room.state.activeSeat === slot.seat) {
        room.state.phase = 'WAITING_THROW';
      }

      const peerSlot = room.players[1 - slot.seat];
      const snapshot = serializeMatchState(room.state);

      log('INFO', 'player_rejoined', { room: code, seat: slot.seat, name: slot.name });

      sendJson(ws, {
        t: 'rejoined',
        room: code,
        seat: slot.seat,
        token: slot.token,
        matchFrames: room.matchFrames,
        oppName: peerSlot ? peerSlot.name : 'Opponent',
        state: snapshot,
      });

      if (peerSlot && peerSlot.connected && peerSlot.ws) {
        sendJson(peerSlot.ws, {
          t: 'peer_reconnected',
          oppName: slot.name,
          state: snapshot,
        });
      }
      return;
    }

    case 'throw': {
      const room = ws.room;
      if (!room || !room.started || !room.state) return;
      if (ws.seat !== room.state.activeSeat) {
        sendJson(ws, { t: 'error', code: 'NOT_YOUR_TURN', err: 'Wait for your turn' });
        return;
      }
      if (room.state.phase !== 'WAITING_THROW') {
        return;
      }

      const throwPayload = {
        x0: clampNum(msg.x0, -1.0, 1.0, 0),
        x1: clampNum(msg.x1, -2.0, 2.0, 0),
        speed: clampNum(msg.speed, 1.0, 24.0, 11.0),
        hook: clampNum(msg.hook, -2.5, 2.5, 0),
        bumpers: Boolean(msg.bumpers),
      };

      room.state.phase = 'BALL_ROLLING';
      room.lastThrow = throwPayload;

      const peerSlot = room.players[1 - ws.seat];
      if (peerSlot && peerSlot.connected && peerSlot.ws) {
        sendJson(peerSlot.ws, {
          t: 'peer_throw',
          seat: ws.seat,
          x0: throwPayload.x0,
          x1: throwPayload.x1,
          speed: throwPayload.speed,
          hook: throwPayload.hook,
          bumpers: throwPayload.bumpers,
        });
      }
      return;
    }

    case 'shot_result': {
      const room = ws.room;
      if (!room || !room.started || !room.state) return;
      if (ws.seat !== room.state.activeSeat) {
        sendJson(ws, { t: 'error', code: 'NOT_YOUR_TURN', err: 'Only the active bowler can report a shot' });
        return;
      }

      const res = applyAuthoritativeShot(
        room.state,
        ws.seat,
        msg.knocked,
        msg.fallenMask,
        msg.wasGutter
      );

      if (res.error) {
        sendJson(ws, { t: 'error', code: 'INVALID_SHOT', err: res.error });
        return;
      }

      log('INFO', 'shot_resolved', {
        room: room.code,
        seat: ws.seat,
        frame: res.shot.frame,
        shot: res.shot.shot,
        knocked: res.shot.knocked,
        scores: [res.state.score0, res.state.score1],
        nextSeat: res.state.activeSeat,
        matchOver: res.state.matchOver,
      });

      broadcastRoom(room, {
        t: 'shot_resolved',
        shot: res.shot,
        state: res.state,
      });
      return;
    }

    case 'emoji': {
      const room = ws.room;
      if (!room || !room.started) return;
      const peerSlot = room.players[1 - ws.seat];
      if (peerSlot && peerSlot.connected && peerSlot.ws) {
        sendJson(peerSlot.ws, {
          t: 'peer_emoji',
          idx: clampNum(msg.idx, 0, 15, 0) | 0,
        });
      }
      return;
    }

    case 'chat': {
      const room = ws.room;
      if (!room || !room.started) return;
      const text = String(msg.text || '').trim().slice(0, 120);
      if (!text) return;
      const peerSlot = room.players[1 - ws.seat];
      if (peerSlot && peerSlot.connected && peerSlot.ws) {
        sendJson(peerSlot.ws, {
          t: 'peer_chat',
          text,
        });
      }
      return;
    }

    case 'leave': {
      detachPlayer(ws, true);
      return;
    }
  }
}

function clampNum(v, min, max, fallback) {
  const n = Number(v);
  if (!Number.isFinite(n)) return fallback;
  return Math.max(min, Math.min(max, n));
}

// ==================== HEARTBEAT & STALE WAITING ROOM CLEANUP ====================

const heartbeat = setInterval(() => {
  wss.clients.forEach((ws) => {
    if (!ws.isAlive) {
      ws.terminate();
      return;
    }
    ws.isAlive = false;
    ws.ping();
  });

  const now = Date.now();
  rooms.forEach((room) => {
    if (!room.started && now - room.createdAt > WAITING_ROOM_TTL_MS) {
      const host = room.players[0];
      if (host && host.ws) {
        sendJson(host.ws, { t: 'error', code: 'ROOM_EXPIRED', err: 'Waiting room timed out' });
      }
      destroyRoom(room, 'waiting_ttl_expired');
    }
  });
}, 15000);
heartbeat.unref();

wss.on('close', () => clearInterval(heartbeat));

function getLanAddresses() {
  const out = [];
  const ifaces = os.networkInterfaces();
  for (const name of Object.keys(ifaces)) {
    for (const info of ifaces[name] || []) {
      if (info.family === 'IPv4' && !info.internal) {
        out.push({ iface: name, ip: info.address });
      }
    }
  }
  return out;
}

if (require.main === module) {
  server.listen(PORT, HOST, () => {
    log('INFO', 'server_listening', { host: HOST, port: PORT });
    console.log(`\nPlayzo Bowling Authoritative Multiplayer Server`);
    console.log(`  Local health:  http://127.0.0.1:${PORT}/health`);
    const lans = getLanAddresses();
    if (lans.length > 0) {
      console.log(`  LAN endpoints (use on phones / second devices on same Wi-Fi):`);
      lans.forEach((l) => console.log(`    [${l.iface}] ws://${l.ip}:${PORT}/ws`));
    }
    console.log(`  Production:    Put behind TLS reverse proxy as wss://your-domain.com/ws\n`);
  });
}

module.exports = { server, wss, rooms };
