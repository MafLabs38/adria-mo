# Sandbox

Two containers, as in production (spec §10.4): the back end, and an nginx standing for the CDN, which serves the built front,
the published snapshot (`/data/`) and the way to the API (`/api/`). Stop the back end: the public page stays online.

The session cookie is `Secure`, and the login page refuses to send a password over plain HTTP: the administration works over
HTTPS (a reverse proxy in front of the port), or on `localhost`; the public page works over plain HTTP too.

Nothing of the maintainer's machine is in this folder. A start script outside the repository sets:

| Variable | What |
|---|---|
| `ADRIAMO_STATE` | a folder outside the repository, holding `data/` and `publish/` (owned by user `1654`, the user of the image), `super-admin-password` (readable by that user) and `mail-ui-auth` (an htpasswd line, `user:hash`, for the page of the mail catcher) |
| `ADRIAMO_SUPER_ADMIN` | the user name of the super-admin created at first start |
| `ADRIAMO_PORT` | the port of the static server (default `8490`) |
| `ADRIAMO_IMAGE` | the back-end image (default `ghcr.io/maflabs38/adria-mo:develop`) |
| `ADRIAMO_SITE` | the built front (default `../../web/dist`) |
| `ADRIAMO_PUBLIC_URL` | the address of the public page, without a trailing slash: the links to the constats in the mails (none when unset) |
| `ADRIAMO_ADMIN_URL` | the address of the administration, without a trailing slash and with its path (for example `https://host.example/admin`): the link of the reminder mails of the messaging (none when unset) |
| `ADRIAMO_STUN_URLS` | the STUN servers of the video room (`stun:host:port`, comma separated); unset, two browsers on the same network still find each other (no public server is chosen for you) |
| `ADRIAMO_MAIL_HOST` | `mail`, the catcher of the `mail` profile, to set the back end up to send to it; unset, mail is not set up and nothing is sent (the sandbox of the pipeline) |
| `ADRIAMO_MAIL_PORT`, `ADRIAMO_MAIL_FROM` | the port of the mail catcher page (default `8492`) and the sender address of the mails (default `adria-mo@sandbox.invalid`) |
| `ADRIAMO_TRUSTED_PROXY` | the address of the HTTPS proxy in front of the port, the only one whose `X-Forwarded-For` is believed (the login limit is per client address); default `127.0.0.1/32`, nothing trusted |

```bash
cd web && yarn build && cd ..
docker compose -f deploy/sandbox/compose.yaml up -d
docker compose -f deploy/sandbox/compose.yaml stop backend   # the public page stays online
```

## Mails

The planned mails (spec §9) go to a mail catcher (Mailpit) in the same compose file, started with `--profile mail` and `ADRIAMO_MAIL_HOST=mail`: nothing is
sent to anyone. Its page, on
`ADRIAMO_MAIL_PORT`, asks for the login of `mail-ui-auth`, and keeps the last 200 mails in memory (a restart empties it). Make
the file with `openssl passwd -apr1`: `printf '%s:%s\n' "$USER_NAME" "$(openssl passwd -apr1 "$PASSWORD")" > mail-ui-auth`.

## Petitions

Signing a petition sends two mails (the link to confirm, then the receipt), so it needs the mail catcher above:
start with `ADRIAMO_MAIL_HOST` set and the `mail` profile, and `ADRIAMO_PUBLIC_URL` as the address the links of the mails point
to. Without them the page says that signing by mail is unavailable. The sandbox serves the site and `/api/` from one address,
so `ADRIAMO__PETITIONS__PUBLICORIGIN` stays empty; set it only when the public site is served from another address.

## Trying it from a phone

The camera, the share target, "Ajouter à l'écran d'accueil" and the sending of photos later need a secure context: HTTPS with
a certificate the phone trusts (`http://localhost` counts as secure, so the e2e tests run on it). Put the sandbox behind your
HTTPS proxy, open its `admin/` page on the phone, or scan the pairing QR code shown on a computer: the code carries the address
the computer used, so open the administration on the computer through the same HTTPS address. `yarn dev` serves the service
worker too (`admin/sw.js`), but on `http://localhost` of the computer only.
