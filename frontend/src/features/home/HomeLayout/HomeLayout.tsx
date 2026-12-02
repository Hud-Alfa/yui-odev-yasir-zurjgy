import { type DragEvent, type ReactNode, useEffect, useRef, useState } from 'react'
import { Button } from '../../../components/Button/Button'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import { texts } from '../../../texts'
import { defaultLayout, moveTile, type Tile, type TileType, tileTypes } from '../layout'
import styles from './HomeLayout.module.css'

const copy = texts.home
const title = (type: TileType) => copy.tileTitles[type]

interface HomeLayoutProps {
  /** Kayıtlı düzen. */
  tiles: Tile[]
  /** Kaydedilemezse false döner; düzen yine bu sayfada kullanılır. */
  onSave: (tiles: Tile[]) => boolean
  header: ReactNode
  renderTile: (type: TileType) => ReactNode
}

export function HomeLayout({ tiles, onSave, header, renderTile }: HomeLayoutProps) {
  const [draft, setDraft] = useState<Tile[] | null>(null)
  const [announcement, setAnnouncement] = useState('')
  const toolbar = useRef<HTMLDivElement>(null)
  const grid = useRef<HTMLDivElement>(null)
  const dragged = useRef<number | null>(null)
  // Taşınan kutunun düğmesi DOM'da yer değiştirince odak kaybolmasın.
  const [focusTarget, setFocusTarget] = useState<string | null>(null)
  const editing = draft !== null
  const shown = draft ?? tiles
  const missing = tileTypes.filter((type) => !shown.some((tile) => tile.type === type))

  const wasEditing = useRef(editing)
  useEffect(() => {
    if (wasEditing.current !== editing) {
      wasEditing.current = editing
      toolbar.current?.querySelector('button')?.focus()
    }
  }, [editing])

  useEffect(() => {
    if (!focusTarget) return
    // Kutu kenara geldiyse aynı kutunun öbür yöndeki düğmesine geçilir.
    const other = focusTarget.endsWith('-up') ? focusTarget.replace(/-up$/, '-down') : focusTarget.replace(/-down$/, '-up')
    const candidates = [focusTarget, other].map((key) =>
      grid.current?.querySelector<HTMLButtonElement>(`[data-focus-key="${key}"]`),
    )
    const enabled = candidates.find((button) => button && !button.disabled)
    ;(enabled ?? toolbar.current?.querySelector('button'))?.focus()
  }, [focusTarget, draft])

  function change(next: Tile[], message: string, focus: string | null = null) {
    setDraft(next)
    setAnnouncement(message)
    setFocusTarget(focus)
  }

  function move(from: number, to: number, focus: string | null) {
    if (!draft || to < 0 || to >= draft.length || from === to) return
    const type = draft[from].type
    change(moveTile(draft, from, to), copy.moved(title(type), to + 1), focus)
  }

  function finish(message: string) {
    setDraft(null)
    setFocusTarget(null)
    setAnnouncement(message)
  }

  const dragProps = (index: number) =>
    editing
      ? {
          draggable: true,
          onDragStart: (event: DragEvent) => {
            dragged.current = index
            event.dataTransfer.effectAllowed = 'move'
            event.dataTransfer.setData('text/plain', shown[index].type)
          },
          onDragOver: (event: DragEvent) => event.preventDefault(),
          onDrop: (event: DragEvent) => {
            event.preventDefault()
            if (dragged.current !== null) move(dragged.current, index, null)
            dragged.current = null
          },
          onDragEnd: () => {
            dragged.current = null
          },
        }
      : {}

  return (
    <div className={styles.home}>
      <div className={`surface ${styles.header}`}>
        <div className={styles.intro}>{header}</div>
        <div className={styles.toolbar} ref={toolbar}>
          {editing ? (
            <>
              <Button icon="check" onClick={() => finish(onSave(draft) ? copy.saved : copy.notSaved)}>
                {copy.save}
              </Button>
              <Button variant="outline" onClick={() => finish(copy.canceled)}>
                {texts.common.cancel}
              </Button>
              <Button
                variant="outline"
                onClick={() => change(defaultLayout.map((tile) => ({ ...tile })), copy.resetDone)}
              >
                {copy.reset}
              </Button>
            </>
          ) : (
            <Button variant="outline" icon="edit" onClick={() => setDraft(tiles.map((tile) => ({ ...tile })))}>
              {copy.edit}
            </Button>
          )}
        </div>
        {editing && <p className={styles.hint}>{copy.dragHint}</p>}
      </div>

      {/* role="status" değil: sayfadaki yükleniyor bildirimleriyle karışmasın. */}
      <p className="visually-hidden" aria-live="polite">
        {announcement}
      </p>

      {editing && missing.length > 0 && (
        <div className={`surface ${styles.add}`} role="group" aria-label={copy.addTitle}>
          {missing.map((type) => (
            <Button
              key={type}
              variant="outline"
              icon="plus"
              onClick={() => change([...draft, { type, width: 'half' }], copy.added(title(type)))}
            >
              {copy.add(title(type))}
            </Button>
          ))}
        </div>
      )}

      {shown.length === 0 ? (
        <StatePanel icon="home" title={copy.emptyTitle}>
          {editing ? copy.emptyEditing : copy.empty}
        </StatePanel>
      ) : (
        <div className={styles.grid} ref={grid}>
          {shown.map((tile, index) => (
            <section
              key={tile.type}
              className={tile.width === 'full' ? `${styles.tile} ${styles.full}` : styles.tile}
              aria-label={title(tile.type)}
              {...dragProps(index)}
            >
              {draft && (
                <div className={`surface ${styles.controls}`} role="group" aria-label={copy.controls(title(tile.type))}>
                  <p className={styles.controlsTitle}>{title(tile.type)}</p>
                  <div className={styles.controlsButtons}>
                    <Button
                      variant="outline"
                      icon="chevronUp"
                      aria-label={`${title(tile.type)}: ${copy.moveUp}`}
                      data-focus-key={`${tile.type}-up`}
                      disabled={index === 0}
                      onClick={() => move(index, index - 1, `${tile.type}-up`)}
                    >
                      {copy.moveUp}
                    </Button>
                    <Button
                      variant="outline"
                      icon="chevronDown"
                      aria-label={`${title(tile.type)}: ${copy.moveDown}`}
                      data-focus-key={`${tile.type}-down`}
                      disabled={index === draft.length - 1}
                      onClick={() => move(index, index + 1, `${tile.type}-down`)}
                    >
                      {copy.moveDown}
                    </Button>
                    <Button
                      variant="outline"
                      aria-label={`${title(tile.type)}: ${tile.width === 'full' ? copy.makeHalf : copy.makeFull}`}
                      onClick={() => {
                        const full = tile.width !== 'full'
                        change(
                          draft.map((item) => (item === tile ? { ...item, width: full ? 'full' : 'half' } : item)),
                          copy.widthChanged(title(tile.type), full),
                        )
                      }}
                    >
                      {tile.width === 'full' ? copy.makeHalf : copy.makeFull}
                    </Button>
                    <Button
                      variant="outline"
                      icon="close"
                      aria-label={`${title(tile.type)}: ${copy.remove}`}
                      onClick={() =>
                        change(
                          draft.filter((item) => item !== tile),
                          copy.removed(title(tile.type)),
                          'remove-fallback',
                        )
                      }
                    >
                      {copy.remove}
                    </Button>
                  </div>
                </div>
              )}
              {renderTile(tile.type)}
            </section>
          ))}
        </div>
      )}
    </div>
  )
}
