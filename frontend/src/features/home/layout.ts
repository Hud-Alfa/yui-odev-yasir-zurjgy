import { isRecord } from '../../api/client'

export const tileTypes = ['accounts', 'total', 'distribution', 'recent', 'month', 'quick'] as const
export type TileType = (typeof tileTypes)[number]
export type TileWidth = 'half' | 'full'
export interface Tile {
  type: TileType
  width: TileWidth
}

export const defaultLayout: readonly Tile[] = [
  { type: 'accounts', width: 'full' },
  { type: 'total', width: 'half' },
  { type: 'distribution', width: 'half' },
  { type: 'recent', width: 'half' },
  { type: 'month', width: 'half' },
  { type: 'quick', width: 'full' },
]

const key = 'paysync.home'
const version = 1

const sameKeys = (value: Record<string, unknown>, keys: string[]) =>
  Object.keys(value).sort().join() === [...keys].sort().join()

/** Yalnızca bu sürümün tam biçimi kabul edilir; fazla alan, bilinmeyen veya tekrarlanan kutu varsayılana döner. */
export function parseLayout(text: string | null): Tile[] {
  const fallback = defaultLayout.map((tile) => ({ ...tile }))
  if (text === null) return fallback
  let data: unknown
  try {
    data = JSON.parse(text)
  } catch {
    return fallback
  }
  if (!isRecord(data) || !sameKeys(data, ['version', 'tiles']) || data.version !== version) return fallback
  if (!Array.isArray(data.tiles)) return fallback
  const tiles: Tile[] = []
  for (const item of data.tiles) {
    if (
      !isRecord(item) ||
      !sameKeys(item, ['type', 'width']) ||
      !tileTypes.includes(item.type as TileType) ||
      (item.width !== 'half' && item.width !== 'full') ||
      tiles.some((tile) => tile.type === item.type)
    ) {
      return fallback
    }
    tiles.push({ type: item.type as TileType, width: item.width })
  }
  return tiles
}

/** Depolama kapalıysa varsayılan kullanılır, uygulama çalışmaya devam eder. */
export function readLayout(): Tile[] {
  try {
    return parseLayout(localStorage.getItem(key))
  } catch {
    return parseLayout(null)
  }
}

/** Yalnızca sürüm, tür, sıra ve genişlik yazılır. Başarısızsa false. */
export function saveLayout(tiles: Tile[]): boolean {
  try {
    localStorage.setItem(key, JSON.stringify({ version, tiles: tiles.map(({ type, width }) => ({ type, width })) }))
    return true
  } catch {
    return false
  }
}

export function moveTile(tiles: Tile[], from: number, to: number): Tile[] {
  const next = [...tiles]
  const [tile] = next.splice(from, 1)
  next.splice(to, 0, tile)
  return next
}
