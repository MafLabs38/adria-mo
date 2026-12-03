# Threat model

> Read by the review agents of review-kit: a finding is blocking only when an attacker named here can reach an asset named here, past the barriers listed here. One page; the maintainer decides what is in it. *(Draft of 2026-12-03, to be confirmed by the maintainer.)*

## What is protected

1. **The people**: residents who appear in a photo or are named in a text. The product is about common areas, never about persons (`docs/spec.md` § 1).
2. **The accounts and sessions** of the administrators, and the keys that sign the sessions.
3. **The original photos and the database**: the evidence of a defect (hash, date of capture). They must not be altered or lost, and they stay on the maintainer's volume.
4. **What the public part shows**: only published, reduced, metadata-free data. A photo or a text that should not be public must not be.
5. **The maintainer's home network and host**, reached through the tunnel.
6. **The signers of a petition**: name, e-mail address and floor, collected without an account and never published; they are erased on withdrawal, and an unconfirmed signature is forgotten after seven days (spec §14.4, §14.6). The reputation of the sender address of the mails is protected by a cap of mails per hour.

## Who may attack, and how

- **Anyone on the internet**, without an account, against the public part and (later) the visitors' contributions: abusive uploads, spam, a photo that exposes a person.
- **Anyone who finds the petition page**, with the public calls it makes (puzzle, sign, confirm, withdraw): flooding it with signatures or confirmation mails, signing in someone else's name (the address owner confirms by clicking, or ignores the mail), using the mails to harass an address, or probing which addresses already signed (the answer is the same in every case).
- **Someone on the network who is not signed in**, against the administration and the API: guessing passwords, stealing or forging a session or a pairing code.
- **The content of a pull request or an issue** written by a stranger or a bot, which may try to steer a review agent or the CI.

## Out of scope

- **The sandbox**: its simple passwords, its invented data and its test mailbox.
- An attacker who already holds the host, the maintainer's accounts or the GitHub organisation.
- The maintainer's own machine and tools.

## Barriers that already hold

- The public part is static and reads only the published snapshot (`constats.json` and published photos); the only public calls to the API are those of the petition page (puzzle, sign, confirm, withdraw: spec §10.2 and §14), and the signature needs a solved puzzle, which carry no cookie, are rate limited, open to one origin only and never return a name or an address. The administration is never linked from it.
- Only public data is published: no account, pending item, original photo or GPS; published photos are re-encoded and carry no metadata.
- Passwords are hashed by ASP.NET Core Identity (PBKDF2, 210 000 iterations, salt per account); an account is locked 15 minutes after 5 failures; sessions are `HttpOnly`, `Secure`, `SameSite=Strict`, and every state-changing request carries the application header.
- A paired phone has its own revocable token; a pairing code works once, for ten minutes at most, and travels in the fragment of the URL (no server receives it). A changed or reset password closes the other sessions.
- Secrets are read from mounted files or the environment; the repository holds none (gitleaks). The API is exposed through an outbound tunnel: no open port.
- The review agents of CI have read-only tools and no shell, and the diff they read is prepared by a step with no model (the action of `MafLabs38/review-kit` that `.github/workflows/ai-review.yml` pins); fork pull requests get no secret.
