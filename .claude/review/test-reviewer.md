# Adria MO: notes for the test reviewer

- A rule of the spec without a test is not done (rule 5 of `CLAUDE.md`). Unit tests are fast: `FakeTimeProvider`, never a real sleep. Integration tests carry `[Trait("Category", "Integration")]`.
- The rules that matter most: the date of first observation comes from the photo and not the upload, the grouping of photos into series, the rights of each role, what is and is not published, and the public page working with the back end down.
- Photos and data in tests are synthetic and small, never a real photo of the building.
