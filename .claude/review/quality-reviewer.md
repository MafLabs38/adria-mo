# Adria MO: notes for the quality reviewer

- The spec is `docs/spec.md` (French): code that contradicts it is what matters most (roles, statuses, the date of first observation taken from the photo, public versus administration).
- Back end: `TimeProvider`, never the wall clock; `CancellationToken` passed down. Warnings are errors with the SonarQube rules, so the analyzers and `dotnet format` own the style.
- Front: Tailwind theme tokens only (no raw colours or sizes), mobile first, a status never by colour alone, JavaScript only in the islands that need it. English in code and technical docs, French in the interface.
