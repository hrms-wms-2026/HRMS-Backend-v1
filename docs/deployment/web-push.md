# Web Push keys

Web Push shows a popup through the user's browser when the web app is closed and no tray is online (DEC-251).
A user who turned "Desktop popups" off gets none, from the browser or the tray (`skipped`, reason `popups_off`).
It is off until all three settings are set. Off means: the API hands browsers no key, and no `web_push`
delivery is written.

| Setting | Secret | Value |
|---|---|---|
| `WebPush__PublicKey` | no | P-256 public key, uncompressed, base64url |
| `WebPush__PrivateKey` | **yes** | its private key, base64url. Keep it in the host's secret store only |
| `WebPush__Subject` | no | a contact for the push services: `mailto:...` or `https://...` |

## Generate a pair

One pair per environment, once:

```bash
npx web-push generate-vapid-keys
```

Keep the pair for as long as the environment lives. A new pair makes every stored browser useless: each one
subscribes again the next time its user opens the web app, and gets no popups until then.

## Outbound access

The API calls the browser vendors' push services over HTTPS (port 443). Allow:

- `fcm.googleapis.com` (Chrome, Edge on some platforms, other Chromium browsers)
- `*.notify.windows.com` (Edge)
- `*.push.services.mozilla.com` (Firefox)
- `*.push.apple.com` (Safari)

The API refuses to send to any other host (`WebPushEndpoints`).

## Check

- The start-up log names a `WebPush` setting that is missing, and warns when the set is incomplete or malformed.
- Signed in, `GET /api/v1/notifications/web-push/public-key` returns the key, or `null` when Web Push is off.
- `notification_deliveries` rows with channel 8 say what happened: `provider_accepted`, or `skipped`/`failed` with a reason.
