# Adria MO: notes for the security reviewer

- The repository is public and holds no data: no real photo, address, name, e-mail, domain of the maintainer's network or secret, not even in a test.
- Photos may show people, names on letter boxes or plates: GPS and metadata are removed from published photos, and the original never leaves the volume.
- Sessions: `HttpOnly`, `Secure`, `SameSite=Strict` cookie plus the application header on every state-changing request; paired-phone tokens are random, revocable and stored hashed; passwords by ASP.NET Core Identity.
- Secrets (first super-administrator, SMTP, R2) are read from mounted files or the environment, never from the repository.
- The sandbox's simple passwords and invented data are out of scope (`docs/THREAT-MODEL.md`).
