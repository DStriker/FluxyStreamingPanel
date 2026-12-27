/**
 * One guide source that failed at fetch, parse or persistence during a manual EPG reload.
 *
 * Safe fields only: the source's identifier, its stored display name and the stable
 * `epg_refresh_*` failure category code. The server never sends the URL, raw guide, exception
 * text or target address here.
 */
export interface EpgReloadFailure {
  /** Identifier of the source, as text. */
  id: string
  /** Display name the source is stored under. */
  name: string
  /** Stable `epg_refresh_*` failure category code. */
  code: string
}
