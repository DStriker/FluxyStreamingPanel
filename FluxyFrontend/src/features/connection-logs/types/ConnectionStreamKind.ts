/**
 * Which medium or content family a connection delivered, spelled the way the endpoint's `kind`
 * parameter spells it.
 *
 * The five members follow the server's append-only `ConnectionStreamKind`: live video and audio
 * connections, on-demand videos, series episodes and the timeshift archive. The connection-log
 * kind selector offers all five; the stream title lookup resolves each from its own table.
 */
export type ConnectionStreamKind = 'video' | 'audio' | 'vod' | 'series' | 'timeshift'
