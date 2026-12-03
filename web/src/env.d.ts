interface ImportMetaEnv {
  /** Where the published snapshot is read from (default `<base>data/`). */
  readonly PUBLIC_ADRIAMO_DATA_URL?: string;
  /**
   * The back end's API (default `/api/v1`). For the administration's pages it must be on their own origin (spec §10.3): the
   * session cookie is `SameSite=Strict` and the API answers no cross-origin request. In a build of the public site only, it is
   * the API that the petition page signs through, and the back end then names that site in `Petitions:PublicOrigin` (spec §14).
   */
  readonly PUBLIC_ADRIAMO_API_URL?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
