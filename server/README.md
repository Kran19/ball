# Playzo Bowling — Authoritative Multiplayer Server

Server-authoritative WebSocket match server for 1v1 Playzo Bowling.

## 1. Local LAN Testing (Two Real Devices on Same Wi-Fi)

1. Install dependencies & start the server on your PC:
   ```powershell
   cd d:\Games\ball\server
   npm install
   npm start
   ```
2. On startup, the server prints your machine's real LAN endpoint, e.g.:
   - `ws://192.168.1.14:8080/ws`
   - Health check: `http://192.168.1.14:8080/health`
3. Ensure Windows Firewall allows inbound TCP `8080` (or `node.exe`) on your Private Wi-Fi profile.
4. Ensure `Assets/Resources/multiplayer_config.json` has:
   ```json
   {
     "environment": "lan",
     "lanServerUrl": "ws://192.168.1.14:8080/ws",
     "productionServerUrl": "wss://your-deployed-server.com/ws"
   }
   ```
5. Build an Android **Development Build** (required because `ProjectSettings.asset` uses `insecureHttpOption: 1` = `DevelopmentOnly`, allowing `ws://` on LAN while still requiring `wss://` in Release builds).
6. Open Playzo Bowling on **Device A** (e.g. Android phone) and **Device B** (second phone or PC):
   - Device A: **ONLINE** → **Test Server** (verifies live RTT) → **Create Room** → note 4-letter code.
   - Device B: **ONLINE** → enter the 4-letter code → **Join**.

> **Important:** Never use `ws://127.0.0.1:PORT` on a phone! `127.0.0.1` always loops back to the phone itself.

## 2. Production Cloud Deployment (WSS / TLS)

Deploy `server/` to any Node/Docker host with built-in TLS (Render, Fly.io, Railway) or behind Nginx (`deploy/nginx-playzo-bowling.conf`):

1. Deploy the Docker image (`Dockerfile`) or `npm start` listening on `PORT`.
2. Verify `https://your-domain.com/health` returns `{"ok":true,...}` and `wss://your-domain.com/ws` upgrades cleanly.
3. Update `Assets/Resources/multiplayer_config.json`:
   ```json
   {
     "environment": "production",
     "lanServerUrl": "ws://192.168.1.14:8080/ws",
     "productionServerUrl": "wss://your-domain.com/ws"
   }
   ```
4. Build Release APK/AAB/iOS: `BowlingMultiplayerConfig` enforces `wss://` and blocks `localhost`/`127.0.0.1` automatically.

## 3. Automated Verification

Run the end-to-end authoritative multiplayer test suite:
```powershell
npm test
```
