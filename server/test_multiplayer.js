'use strict';

/**
 * End-to-end automated verification suite for Playzo Bowling authoritative multiplayer server.
 * Exercises real TCP/WebSocket connections (zero mocks) for all required scenarios:
 *  1. Server unavailable (refused connection)
 *  2. Server available (/health HTTP + WebSocket ping_check)
 *  3. Room creation (unique code, host seat 0, reconnect token)
 *  4. Joining with an invalid / unknown room code
 *  5. Joining with a valid code (guest seat 1, peer_joined, match_start on both)
 *  6. Joining a full room (rejected with ROOM_FULL)
 *  7. Out-of-turn throw rejection & cheated pin-count rejection
 *  8. Both players taking turns + binary snapshot forwarding + strike/spare/gutter sync
 *  9. Mid-match player disconnect + reconnect within grace window + exact state resync
 * 10. Full 5-frame match completion including 5th-frame bonus ball + identical final scores & winner
 */

const assert = require('assert');
const http = require('http');
const os = require('os');
const WebSocket = require('ws');
const { server, wss } = require('./server');

function getLanIp() {
  const ifaces = os.networkInterfaces();
  for (const name of Object.keys(ifaces)) {
    for (const info of ifaces[name] || []) {
      if (info.family === 'IPv4' && !info.internal) return info.address;
    }
  }
  return '127.0.0.1';
}

class TestClient {
  constructor(url) {
    this.url = url;
    this.ws = null;
    this.jsonQueue = [];
    this.binQueue = [];
    this.waiters = [];
  }

  connect() {
    return new Promise((resolve, reject) => {
      const ws = new WebSocket(this.url);
      this.ws = ws;
      ws.on('open', () => resolve());
      ws.on('error', (err) => reject(err));
      ws.on('message', (data, isBinary) => {
        if (isBinary) {
          this.binQueue.push(Buffer.from(data));
          this._flushWaiters();
        } else {
          const msg = JSON.parse(data.toString('utf8'));
          this.jsonQueue.push(msg);
          this._flushWaiters();
        }
      });
    });
  }

  _flushWaiters() {
    for (let i = this.waiters.length - 1; i >= 0; i--) {
      const w = this.waiters[i];
      if (w.kind === 'json') {
        const idx = this.jsonQueue.findIndex(w.pred);
        if (idx >= 0) {
          const [item] = this.jsonQueue.splice(idx, 1);
          clearTimeout(w.timer);
          this.waiters.splice(i, 1);
          w.resolve(item);
        }
      } else if (w.kind === 'bin' && this.binQueue.length > 0) {
        const item = this.binQueue.shift();
        clearTimeout(w.timer);
        this.waiters.splice(i, 1);
        w.resolve(item);
      }
    }
  }

  waitJson(pred, timeoutMs = 4000) {
    const idx = this.jsonQueue.findIndex(pred);
    if (idx >= 0) return Promise.resolve(this.jsonQueue.splice(idx, 1)[0]);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        reject(new Error(`Timeout waiting for JSON message. Queued: ${JSON.stringify(this.jsonQueue)}`));
      }, timeoutMs);
      this.waiters.push({ kind: 'json', pred, resolve, timer });
    });
  }

  waitBinary(timeoutMs = 4000) {
    if (this.binQueue.length > 0) return Promise.resolve(this.binQueue.shift());
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Timeout waiting for binary packet')), timeoutMs);
      this.waiters.push({ kind: 'bin', resolve, timer });
    });
  }

  sendJson(obj) {
    this.ws.send(JSON.stringify(obj));
  }

  sendBin(buf) {
    this.ws.send(buf, { binary: true });
  }

  close() {
    if (this.ws) {
      try { this.ws.terminate(); } catch {}
    }
  }
}

function httpGetJson(url) {
  return new Promise((resolve, reject) => {
    http.get(url, (res) => {
      let body = '';
      res.on('data', (c) => (body += c));
      res.on('end', () => {
        try { resolve({ status: res.statusCode, json: JSON.parse(body) }); }
        catch (e) { reject(e); }
      });
    }).on('error', reject);
  });
}

async function runTests() {
  const results = [];
  const pass = (name, detail = '') => {
    results.push({ name, ok: true, detail });
    console.log(`  [PASS] ${name}${detail ? ` — ${detail}` : ''}`);
  };

  // Start server on ephemeral test port bound to 0.0.0.0 so we can test via real LAN IP
  await new Promise((resolve) => server.listen(0, '0.0.0.0', resolve));
  const port = server.address().port;
  const lanIp = getLanIp();
  const wsUrl = `ws://${lanIp}:${port}/ws`;
  const healthUrl = `http://${lanIp}:${port}/health`;
  console.log(`\nRunning Playzo Bowling Multiplayer Tests against live LAN endpoint ${wsUrl}\n`);

  const clientsToCleanup = [];

  try {
    // 1. Server unavailable (closed port)
    const deadClient = new TestClient(`ws://127.0.0.1:59997/ws`);
    let refused = false;
    try {
      await deadClient.connect();
    } catch (err) {
      refused = true;
    }
    assert.strictEqual(refused, true, 'Connecting to unavailable port must fail');
    pass('1. Server unavailable', 'Connection cleanly rejected on unreachable port');

    // 2. Server available (/health + WS ping_check over LAN IP)
    const health = await httpGetJson(healthUrl);
    assert.strictEqual(health.status, 200);
    assert.strictEqual(health.json.ok, true);
    const probe = new TestClient(wsUrl);
    clientsToCleanup.push(probe);
    await probe.connect();
    await probe.waitJson((m) => m.t === 'connected');
    probe.sendJson({ t: 'ping_check' });
    const pong = await probe.waitJson((m) => m.t === 'pong_check');
    assert.ok(pong.serverTime > 0);
    probe.close();
    pass('2. Server available (LAN)', `/health 200 OK + WS handshake & pong_check on ${wsUrl}`);

    // 3. Room creation
    const host = new TestClient(wsUrl);
    clientsToCleanup.push(host);
    await host.connect();
    await host.waitJson((m) => m.t === 'connected');
    host.sendJson({ t: 'create', name: 'Alice', matchFrames: 5 });
    const created = await host.waitJson((m) => m.t === 'created');
    assert.match(created.room, /^[A-Z]{4}$/);
    assert.strictEqual(created.seat, 0);
    assert.strictEqual(created.matchFrames, 5);
    assert.ok(created.token && created.token.length >= 16);
    const roomCode = created.room;
    const hostToken = created.token;
    pass('3. Room creation', `Room ${roomCode} created (seat=0, 5 frames, token issued)`);

    // 4. Joining with an invalid / unknown code
    const badGuest = new TestClient(wsUrl);
    clientsToCleanup.push(badGuest);
    await badGuest.connect();
    await badGuest.waitJson((m) => m.t === 'connected');
    badGuest.sendJson({ t: 'join', room: 'ZZZZ', name: 'Intruder' });
    const notFound = await badGuest.waitJson((m) => m.t === 'error');
    assert.strictEqual(notFound.code, 'ROOM_NOT_FOUND');
    badGuest.sendJson({ t: 'join', room: '12', name: 'Intruder' });
    const badFmt = await badGuest.waitJson((m) => m.t === 'error');
    assert.strictEqual(badFmt.code, 'INVALID_CODE');
    badGuest.close();
    pass('4. Invalid room code rejected', `Codes: ${notFound.code}, ${badFmt.code}`);

    // 5. Joining with a valid code
    const guest = new TestClient(wsUrl);
    clientsToCleanup.push(guest);
    await guest.connect();
    await guest.waitJson((m) => m.t === 'connected');
    guest.sendJson({ t: 'join', room: roomCode, name: 'Bob' });

    const [joinedMsg, peerJoinedMsg, hostStart, guestStart] = await Promise.all([
      guest.waitJson((m) => m.t === 'joined'),
      host.waitJson((m) => m.t === 'peer_joined'),
      host.waitJson((m) => m.t === 'match_start'),
      guest.waitJson((m) => m.t === 'match_start'),
    ]);
    assert.strictEqual(joinedMsg.seat, 1);
    assert.strictEqual(joinedMsg.oppName, 'Alice');
    assert.strictEqual(peerJoinedMsg.oppName, 'Bob');
    assert.deepStrictEqual(hostStart.state, guestStart.state);
    assert.strictEqual(hostStart.state.activeSeat, 0);
    const guestToken = joinedMsg.token;
    pass('5. Valid room join + authoritative match_start', `Bob joined ${roomCode}; both received identical initial state`);

    // 6. Joining a full room
    const third = new TestClient(wsUrl);
    clientsToCleanup.push(third);
    await third.connect();
    await third.waitJson((m) => m.t === 'connected');
    third.sendJson({ t: 'join', room: roomCode, name: 'Charlie' });
    const fullErr = await third.waitJson((m) => m.t === 'error');
    assert.strictEqual(fullErr.code, 'ROOM_FULL');
    third.close();
    pass('6. Full room rejected', `3rd player rejected with ${fullErr.code}`);

    // 7. Out-of-turn throw rejection
    guest.sendJson({ t: 'throw', x0: 0, x1: 0, speed: 12, hook: 0, bumpers: false });
    const turnErr = await guest.waitJson((m) => m.t === 'error');
    assert.strictEqual(turnErr.code, 'NOT_YOUR_TURN');
    pass('7. Turn authority enforced', `Out-of-turn throw rejected (${turnErr.code})`);

    // Helper: play one authoritative shot for active client
    async function playShot(actorClient, spectatorClient, actorName, fallenMask, wasGutter = false) {
      actorClient.sendJson({ t: 'throw', x0: 0.15, x1: 0.05, speed: 13.5, hook: -0.2, bumpers: false });
      const pt = await spectatorClient.waitJson((m) => m.t === 'peer_throw');
      assert.ok(Math.abs(pt.speed - 13.5) < 0.01);

      // Send a realistic 310-byte binary snapshot (type 3) and confirm spectator receives it
      const snap = Buffer.alloc(310);
      snap[0] = 3;
      snap[1] = 1;
      actorClient.sendBin(snap);
      const recvSnap = await spectatorClient.waitBinary();
      assert.strictEqual(recvSnap.length, 310);
      assert.strictEqual(recvSnap[0], 3);

      // Count bits in mask
      let k = 0;
      for (let i = 0; i < 10; i++) if ((fallenMask & (1 << i)) !== 0) k++;
      actorClient.sendJson({ t: 'shot_result', knocked: k, fallenMask, wasGutter });

      const [rHost, rGuest] = await Promise.all([
        actorClient.waitJson((m) => m.t === 'shot_resolved'),
        spectatorClient.waitJson((m) => m.t === 'shot_resolved'),
      ]);
      assert.deepStrictEqual(rHost.state, rGuest.state, `${actorName} shot state mismatch between clients`);
      return rHost;
    }

    // 8. Frame 1: Host strikes (all 10 pins), Guest scores 7 then spare (remaining 3 pins)
    const f1Host = await playShot(host, guest, 'Host F1S1', 0x3FF);
    assert.strictEqual(f1Host.shot.isStrike, true);
    assert.strictEqual(f1Host.state.activeSeat, 1);

    // Guest F1S1: knocks pins 0..6 (7 pins), leaving pins 7,8,9 (mask 0x380)
    const f1Guest1 = await playShot(guest, host, 'Guest F1S1', 0x07F);
    assert.strictEqual(f1Guest1.shot.knocked, 7);
    assert.strictEqual(f1Guest1.state.standingMask, 0x380);
    assert.strictEqual(f1Guest1.state.activeSeat, 1);

    // Guest F1S2: attempt to cheat by reporting 0x3FF (10 pins) when only 3 stand -> server MUST clamp to 3 (spare)!
    guest.sendJson({ t: 'throw', x0: -0.1, x1: 0.2, speed: 12.0, hook: 0, bumpers: false });
    await host.waitJson((m) => m.t === 'peer_throw');
    guest.sendJson({ t: 'shot_result', knocked: 10, fallenMask: 0x3FF, wasGutter: false });
    const [f1Guest2H, f1Guest2G] = await Promise.all([
      host.waitJson((m) => m.t === 'shot_resolved'),
      guest.waitJson((m) => m.t === 'shot_resolved'),
    ]);
    assert.strictEqual(f1Guest2H.shot.knocked, 3, 'Server must clamp fallenMask to standing pins (3)');
    assert.strictEqual(f1Guest2H.shot.isSpare, true);
    assert.strictEqual(f1Guest2H.state.currentFrame, 2);
    assert.strictEqual(f1Guest2H.state.activeSeat, 0);
    assert.deepStrictEqual(f1Guest2H.state, f1Guest2G.state);
    pass('8. Multi-turn strike/spare + snapshot + anti-cheat validation', 'Host X, Guest 7 / (clamped from cheated 10 -> 3), both clients synced at Frame 2');

    // 9. Mid-match disconnect & reconnect within grace window
    guest.close();
    const peerDisc = await host.waitJson((m) => m.t === 'peer_disconnected');
    assert.strictEqual(peerDisc.oppName, 'Bob');

    const guestReconn = new TestClient(wsUrl);
    clientsToCleanup.push(guestReconn);
    await guestReconn.connect();
    await guestReconn.waitJson((m) => m.t === 'connected');
    guestReconn.sendJson({ t: 'rejoin', room: roomCode, token: guestToken });

    const [rejoinedMsg, peerReconnMsg] = await Promise.all([
      guestReconn.waitJson((m) => m.t === 'rejoined'),
      host.waitJson((m) => m.t === 'peer_reconnected'),
    ]);
    assert.strictEqual(rejoinedMsg.seat, 1);
    assert.strictEqual(rejoinedMsg.state.currentFrame, 2);
    assert.deepStrictEqual(rejoinedMsg.state, peerReconnMsg.state);
    pass('9. Disconnect & reconnect with state resync', `Bob reconnected to ${roomCode} at Frame 2 with exact server state`);

    // 10. Play remaining Frames 2..5 to match completion (including 5th-frame strike + 2 bonus balls!)
    // Frame 2: Host 4 + 5 = 9 (resolves Frame 1 strike -> 19, Frame 2 -> 28); Guest Gutter 0 + 6 = 6 (resolves F1 spare -> 10, F2 -> 16)
    await playShot(host, guestReconn, 'Host F2S1', 0x00F); // 4
    await playShot(host, guestReconn, 'Host F2S2', 0x1F0); // 5
    const f2G1 = await playShot(guestReconn, host, 'Guest F2S1', 0x000, true); // gutter
    assert.strictEqual(f2G1.shot.wasGutter, true);
    await playShot(guestReconn, host, 'Guest F2S2', 0x03F); // 6

    // Frame 3: Host 5 + 3 = 8; Guest 8 + 1 = 9
    await playShot(host, guestReconn, 'Host F3S1', 0x01F);
    await playShot(host, guestReconn, 'Host F3S2', 0x0E0);
    await playShot(guestReconn, host, 'Guest F3S1', 0x0FF);
    await playShot(guestReconn, host, 'Guest F3S2', 0x100);

    // Frame 4: Host 6 + 2 = 8; Guest 4 + 4 = 8
    await playShot(host, guestReconn, 'Host F4S1', 0x03F);
    await playShot(host, guestReconn, 'Host F4S2', 0x0C0);
    await playShot(guestReconn, host, 'Guest F4S1', 0x00F);
    await playShot(guestReconn, host, 'Guest F4S2', 0x0F0);

    // Frame 5 (Final frame): Host rolls X + 7 + 2 (3 balls!); Guest rolls 5 + 3 (2 balls) -> MATCH_OVER
    const h5s1 = await playShot(host, guestReconn, 'Host F5S1', 0x3FF);
    assert.strictEqual(h5s1.state.matchOver, false);
    assert.strictEqual(h5s1.state.activeSeat, 0);
    assert.strictEqual(h5s1.state.currentShot, 2);
    await playShot(host, guestReconn, 'Host F5S2', 0x07F); // 7
    const h5s3 = await playShot(host, guestReconn, 'Host F5S3', 0x180); // 2 -> hand to Guest
    assert.strictEqual(h5s3.state.activeSeat, 1);
    assert.strictEqual(h5s3.state.matchOver, false);

    await playShot(guestReconn, host, 'Guest F5S1', 0x01F); // 5
    const finalRes = await playShot(guestReconn, host, 'Guest F5S2', 0x0E0); // 3 -> MATCH OVER!

    assert.strictEqual(finalRes.state.matchOver, true);
    // Expected official totals:
    // Host: F1(10+4+5=19) + F2(9 -> 28) + F3(8 -> 36) + F4(8 -> 44) + F5(10+7+2=19 -> 63)
    // Guest: F1(7+3+0=10) + F2(6 -> 16) + F3(9 -> 25) + F4(8 -> 33) + F5(8 -> 41)
    assert.strictEqual(finalRes.state.score0, 63);
    assert.strictEqual(finalRes.state.score1, 41);
    assert.strictEqual(finalRes.state.winnerSeat, 0);
    pass('10. Full 5-frame match completion + 3rd bonus ball', `Final authoritative score Alice 63 vs Bob 41 (winnerSeat=0), identical on both clients`);

    console.log(`\nALL ${results.length}/${results.length} MULTIPLAYER SERVER TESTS PASSED!\n`);
  } finally {
    clientsToCleanup.forEach((c) => c.close());
    wss.clients.forEach((ws) => ws.terminate());
    await new Promise((resolve) => wss.close(resolve));
    await new Promise((resolve) => server.close(resolve));
  }
}

runTests().catch((err) => {
  console.error('\n[FAIL] Multiplayer test failed:', err);
  process.exit(1);
});
