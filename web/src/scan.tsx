import { useEffect, useRef, useState } from 'react'
import { call, useData } from './api'
import { useApp } from './app'
import type { Found, Lot } from './types'
import { useAction } from './ui'

/** A field for a handheld scanner, which types the code and presses Enter, with the phone camera as a second way. */
export function ScanField({ label, onCode, autoFocus }: { label: string; onCode: (code: string) => Promise<unknown>; autoFocus?: boolean }) {
  const { t } = useApp()
  const [code, setCode] = useState('')
  const [camera, setCamera] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  const action = useAction()
  const send = (value: string) => { if (value.trim()) action.run(async () => { await onCode(value.trim()); setCode(''); input.current?.focus() }) }
  return (
    <div className="full">
      <label className="field"><span>{label}</span>
        <span className="inline"><input ref={input} autoFocus={autoFocus} value={code} autoComplete="off" autoCapitalize="characters" spellCheck={false} onChange={e => setCode(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); send(code) } }} />
          <button type="button" disabled={action.busy} onClick={() => send(code)}>{t('scan.find')}</button><button type="button" aria-pressed={camera} onClick={() => setCamera(!camera)}>{t(camera ? 'scan.cameraOff' : 'scan.camera')}</button></span></label>
      {action.problem}
      {camera && <Camera onCode={value => { setCamera(false); send(value) }} />}
    </div>
  )
}

function Camera({ onCode }: { onCode: (code: string) => void }) {
  const { t } = useApp()
  const video = useRef<HTMLVideoElement>(null)
  const [failed, setFailed] = useState(false)
  const found = useRef(onCode)
  found.current = onCode
  useEffect(() => {
    let stop: (() => void) | undefined
    let ended = false
    // Loaded only when the camera is used, because it is large.
    import('@zxing/browser').then(z => new z.BrowserMultiFormatReader().decodeFromConstraints({ video: { facingMode: 'environment' } }, video.current!, (result, _, controls) => {
      if (!result || ended) return
      ended = true
      controls.stop()
      found.current(result.getText())
    })).then(controls => { if (ended) controls.stop(); else stop = () => controls.stop() }).catch(() => { if (!ended) setFailed(true) })
    return () => { ended = true; stop?.() }
  }, [])
  return failed ? <p className="problem" role="alert">{t('scan.noCamera')}</p> : <video ref={video} className="camera" muted playsInline />
}

/** Chooses batches or serial numbers. What is not chosen is taken oldest first. */
export function LotPicker({ itemIds, value, onChange }: { itemIds: number[]; value: Lot[]; onChange: (lots: Lot[]) => void }) {
  const { t, items, num } = useApp()
  const [wrong, setWrong] = useState('')
  const { data } = useData<Lot[]>(itemIds.length === 1 ? `/lots?itemId=${itemIds[0]}` : null)
  const add = (lot: Lot) => { setWrong(''); if (!value.some(l => l.id === lot.id)) onChange([...value, lot]) }
  const scanned = async (code: string) => {
    const hit = (await call<Found[]>('GET', `/scan?code=${encodeURIComponent(code)}`)).find(f => f.kind === 'lot' && itemIds.includes(f.itemId) && f.quantity > 0)
    if (hit) add({ id: hit.id, number: hit.number, itemId: hit.itemId, onHand: hit.quantity, supplierNumber: '', source: '', createdOn: '', onHold: false })
    else setWrong(code)
  }
  const free = data?.filter(l => l.onHand > 0 && !value.some(v => v.id === l.id)).reverse() ?? []
  return (
    <fieldset><legend>{t('lots.pick')}</legend><p className="muted">{t('lots.pickHint')}</p>
      <ScanField label={t('scan.number')} onCode={scanned} />
      {free.length > 0 && <select className="spaced" aria-label={t('lots.choose')} value="" onChange={e => add(free.find(l => l.id === Number(e.target.value))!)}><option value="">{t('lots.choose')}</option>{free.map(l => <option key={l.id} value={l.id}>{l.number} ({num(l.onHand)})</option>)}</select>}
      {wrong && <p className="problem" role="alert">{t('lots.wrong', { n: wrong })}</p>}
      {value.length > 0 && <ul className="chips">{value.map(l => <li key={l.id}>{l.number}{itemIds.length > 1 && <small>{items.get(l.itemId)?.code}</small>}<button type="button" aria-label={`${t('remove')} ${l.number}`} onClick={() => onChange(value.filter(v => v.id !== l.id))}>×</button></li>)}</ul>}
    </fieldset>
  )
}
