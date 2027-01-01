/**
 * The common paged envelope of Player API list endpoints.
 */
export default interface PlayerApiPage<T> {
  items: T[]
  page: number
  limit: number
  total: number
}
