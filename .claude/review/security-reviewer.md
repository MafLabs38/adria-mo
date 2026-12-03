# Adria MO: notes for the security reviewer

- The threat model is `docs/THREAT-MODEL.md`. Photos may show people, names on letter boxes or plates: that is what published photos must never carry.
- Secrets (first super-administrator, SMTP, R2) are read from mounted files or the environment, never from the repository.
