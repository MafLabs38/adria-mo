# Adria MO: notes for the architecture reviewer

- The rules are in `CLAUDE.md` (public part independent of the back end, layers, integrable front) and `docs/spec.md` § 10: a public read that calls the API is the first thing to look for.
- A failed publication, a full disk or an unreachable SMTP server is a named state the administrator sees; nothing retries without bound or loses a photo.
