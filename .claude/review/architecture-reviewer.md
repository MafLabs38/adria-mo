# Adria MO: notes for the architecture reviewer

- Two parts (`docs/spec.md` §10): a **public part** (Astro, static) that reads only the published snapshot and must stay up when the back end is down, and an **administration** (.NET API + SQLite + photos on disk) behind a login. A public read that calls the API is the first thing to look for.
- Only public data is published: nothing of the administration (account, pending item, original photo, GPS) reaches the snapshot.
- The front stays integrable in Adria Résidents (§ 10.5): same stack and theme, base path from `import.meta.env.BASE_URL`, never hard-coded.
- Layers (rule 4 of `CLAUDE.md`): product rules in `AdriaMo.Core` (no ASP.NET, no storage), thin endpoints under `/api/v1`, settings as `ADRIAMO__*`.
- A failed publication, a full disk or an unreachable SMTP server is a named state the administrator sees; nothing retries without bound or loses a photo.
