import { useEffect, useState } from 'react'
import { call, useData } from '../api'
import { useApp, type Text } from '../app'
import { usePlaces } from '../places'
import { LotPicker } from '../scan'
import type { CountSheet, CountSummary, Lot, StockSpot, Transfer, Warehouse } from '../types'
import { Confirm, Dialog, Fields, Form, ItemName, Loading, RecordForm, Table, useAction, useHash } from '../ui'

const tabs: { key: string; label: Text; page: (p: { id: number }) => React.ReactNode }[] = [
  { key: 'stock', label: 'places.stock', page: Stock }, { key: 'transfers', label: 'places.transfers', page: Transfers }, { key: 'counts', label: 'counts.title', page: Counts }, { key: 'warehouses', label: 'places.warehouses', page: Warehouses },
]

export function PlacesPage() {
  const { t } = useApp()
  const [, tab, id] = useHash()
  const current = tabs.find(x => x.key === tab) ?? tabs[0]
  return (
    <>
      <div className="title"><h1>{t('nav.places')}</h1></div>
      <div className="tabs" role="group" aria-label={t('nav.places')}>{tabs.map(x => <button key={x.key} aria-pressed={x === current} onClick={() => { location.hash = `#/places/${x.key}` }}>{t(x.label)}</button>)}</div>
      <current.page key={current.key} id={Number(id ?? 0)} />
    </>
  )
}

interface Move { itemId: number; from: number; quantity: number }

function Stock() {
  const { t, items, meta, named, num, unit, can } = useApp()
  const places = usePlaces()
  const { data, error, reload } = useData<StockSpot[]>('/stock-places')
  const [warehouse, setWarehouse] = useState(0)
  const [search, setSearch] = useState('')
  const [move, setMove] = useState<Move>()
  if (!data) return <Loading error={error} />
  const text = search.trim().toLocaleLowerCase()
  // One line for an item on a shelf, with its numbers under it.
  const rows = new Map<string, { itemId: number; placeId: number; quantity: number; lots: string[] }>()
  for (const s of data) {
    const row = rows.get(`${s.placeId}-${s.itemId}`) ?? { itemId: s.itemId, placeId: s.placeId, quantity: 0, lots: [] }
    rows.set(`${s.placeId}-${s.itemId}`, { ...row, quantity: row.quantity + s.quantity, lots: s.lot ? [...row.lots, s.lot] : row.lots })
  }
  const shown = [...rows.values()].filter(r => {
    const item = items.get(r.itemId)
    return (!warehouse || places.all.get(r.placeId)?.warehouse.id === warehouse) && (!text || [item?.code, item?.name, item?.nameEn, places.name(r.placeId), ...r.lots].some(x => x?.toLocaleLowerCase().includes(text)))
  }).sort((a, b) => places.name(a.placeId).localeCompare(places.name(b.placeId)) || (items.get(a.itemId)?.code ?? '').localeCompare(items.get(b.itemId)?.code ?? ''))
  return (
    <>
      <p className="muted">{t('places.hint')}</p>
      <div className="filters">
        <input type="search" aria-label={t('places.search')} placeholder={t('places.search')} value={search} onChange={e => setSearch(e.target.value)} />
        {meta.warehouses.length > 1 && <select aria-label={t('places.warehouse')} value={warehouse} onChange={e => setWarehouse(Number(e.target.value))}><option value={0}>{t('places.allWarehouses')}</option>{meta.warehouses.map(w => <option key={w.id} value={w.id}>{named(w)}</option>)}</select>}
      </div>
      <Table head={[t('places.place'), t('product'), '#' + t('quantity'), t('lots.title'), '']}>
        {shown.map(r => <tr key={`${r.placeId}-${r.itemId}`}><td><b>{places.name(r.placeId)}</b></td><td><ItemName id={r.itemId} /></td><td className="n">{num(r.quantity)} {unit(items.get(r.itemId)?.stockUnit ?? '')}</td>
          <td>{r.lots.length > 0 && <small>{r.lots.slice(0, 4).join(', ')}{r.lots.length > 4 && ` +${r.lots.length - 4}`}</small>}</td>
          <td className="n">{can('MoveStock') && <button onClick={() => setMove({ itemId: r.itemId, from: r.placeId, quantity: r.quantity })}>{t('places.move')}</button>}</td></tr>)}
      </Table>
      {move && <MoveForm move={move} onClose={() => setMove(undefined)} onDone={() => { setMove(undefined); reload() }} />}
    </>
  )
}

function MoveForm({ move, onClose, onDone }: { move: Move; onClose: () => void; onDone: () => void }) {
  const { t, items, named, num, unit } = useApp()
  const places = usePlaces()
  const item = items.get(move.itemId)!
  const [v, set] = useState({ quantity: move.quantity, toPlaceId: 0 })
  const [lots, setLots] = useState<Lot[]>([])
  return (
    <Dialog title={t('places.moveOf', { n: named(item) })} onClose={onClose}>
      <p>{t('places.lies', { n: `${num(move.quantity)} ${unit(item.stockUnit)}`, p: places.name(move.from) })}</p>
      <Form submit={t('places.move')} onSubmit={async () => { await call('POST', '/transfers', { itemId: item.id, fromPlaceId: move.from, ...v, lots: lots.map(l => l.id) }); onDone() }}>
        <Fields value={v} set={set} fields={[{ key: 'toPlaceId', label: t('places.to'), options: places.options().filter(([id]) => id !== move.from) }, { key: 'quantity', label: t('quantity'), type: 'number', max: move.quantity, step: item.wholeUnits ? 1 : undefined }]} />
        {item.tracking !== 'None' && <LotPicker itemIds={[item.id]} value={lots} onChange={setLots} />}
      </Form>
    </Dialog>
  )
}

function Transfers() {
  const { t, num, unit, items, lang } = useApp()
  const places = usePlaces()
  const { data, error } = useData<Transfer[]>('/transfers')
  if (!data) return <Loading error={error} />
  return (
    <>
      <p className="muted">{t('places.transferHint')}</p>
      <Table head={[t('places.transfer'), t('product'), '#' + t('quantity'), t('places.from'), t('places.to'), t('date')]}>
        {data.map(x => <tr key={x.number}><td><b>{x.number}</b></td><td><ItemName id={x.itemId} /></td><td className="n">{num(x.quantity)} {unit(items.get(x.itemId)?.stockUnit ?? '')}</td><td>{places.name(x.from)}</td><td>{places.name(x.to)}</td><td>{new Date(x.at).toLocaleString(lang, { dateStyle: 'medium', timeStyle: 'short' })}<small>{x.by}</small></td></tr>)}
      </Table>
    </>
  )
}

function Warehouses() {
  const { t, meta, named, can, reloadMeta } = useApp()
  const [warehouse, setWarehouse] = useState<Omit<Warehouse, 'id' | 'places'> & { id?: number }>()
  const [place, setPlace] = useState<{ id?: number; code: string; active: boolean; warehouseId: number }>()
  const manage = can('MoveStock')
  const done = () => { setWarehouse(undefined); setPlace(undefined); reloadMeta() }
  return (
    <>
      <div className="title"><p className="muted">{t('places.warehousesHint')}</p>{manage && <button className="primary" onClick={() => setWarehouse({ code: '', name: '', nameEn: '', active: true })}>{t('places.newWarehouse')}</button>}</div>
      {meta.warehouses.map(w => (
        <section key={w.id}>
          <div className="title"><h2>{named(w)} <small>{w.code}</small>{!w.active && <span className="tag">{t('inactive')}</span>}</h2>{manage && <span className="buttons"><button onClick={() => setWarehouse(w)}>{t('edit')}</button>{w.active && <button onClick={() => setPlace({ code: '', active: true, warehouseId: w.id })}>{t('places.newShelf')}</button>}</span>}</div>
          <ul className="chips">{w.places.filter(p => p.code).map(p => <li key={p.id} className={p.active ? '' : 'muted'}>{p.code}{!p.active && <small>{t('inactive')}</small>}{manage && <button className="link" aria-label={`${t('edit')} ${p.code}`} onClick={() => setPlace({ ...p, warehouseId: w.id })}>{t('edit')}</button>}</li>)}
            {w.places.every(p => !p.code) && <li className="muted">{t('places.noShelves')}</li>}</ul>
        </section>
      ))}
      {warehouse && <RecordForm title={warehouse.id ? named(warehouse) : t('places.newWarehouse')} start={warehouse} onClose={() => setWarehouse(undefined)} onDone={done} save={v => (v.id ? call('PUT', `/warehouses/${v.id}`, v) : call('POST', '/warehouses', v))}
        fields={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'active', label: t('active'), type: 'check', when: v => !!v.id }]} />}
      {place && <RecordForm title={place.id ? place.code : t('places.newShelf')} start={place} onClose={() => setPlace(undefined)} onDone={done} save={v => (v.id ? call('PUT', `/places/${v.id}`, v) : call('POST', `/warehouses/${v.warehouseId}/places`, v))}
        fields={[{ key: 'code', label: t('places.shelfCode'), hint: t('places.shelfHint') }, { key: 'active', label: t('active'), type: 'check', when: v => !!v.id }]} />}
    </>
  )
}

function Counts({ id }: { id: number }) {
  const { t, meta, named, date, num, can } = useApp()
  const { data, error, reload } = useData<CountSummary[]>('/counts')
  const [starting, setStarting] = useState(false)
  if (id) return <Sheet key={id} id={id} />
  if (!data) return <Loading error={error} />
  const warehouses = meta.warehouses.filter(w => w.active)
  return (
    <>
      <div className="title"><p className="muted">{t('counts.hint')}</p>{can('AdjustStock') && <button className="primary" onClick={() => setStarting(true)}>{t('counts.new')}</button>}</div>
      <Table head={[t('counts.sheet'), t('places.warehouse'), t('status'), '#' + t('counts.counted'), '#' + t('counts.different'), '']}>
        {data.map(c => <tr key={c.id}><td><b>{c.number}</b><small>{date(c.startedOn)} · {c.createdBy}</small></td><td>{named(meta.warehouses.find(w => w.id === c.warehouseId))}</td>
          <td><span className={`tag ${c.finishedOn ? 'good' : c.cancelledOn ? '' : 'warn'}`}>{t(c.finishedOn ? 'counts.finished' : c.cancelledOn ? 'counts.cancelled' : 'counts.open')}</span><small>{c.finishedOn && `${date(c.finishedOn)} · ${c.finishedBy}`}</small></td>
          <td className="n">{num(c.counted)} / {num(c.lines)}</td><td className="n">{num(c.different)}</td><td className="n"><a href={`#/places/counts/${c.id}`}>{t(c.finishedOn || c.cancelledOn ? 'counts.see' : 'counts.enter')}</a></td></tr>)}
      </Table>
      {starting && <RecordForm title={t('counts.new')} start={{ warehouseId: warehouses[0]?.id ?? 0 }} submit={t('counts.start')} onClose={() => setStarting(false)} onDone={() => { setStarting(false); reload() }}
        save={async v => { location.hash = `#/places/counts/${(await call<{ id: number }>('POST', '/counts', v)).id}` }} fields={[{ key: 'warehouseId', label: t('places.warehouse'), options: warehouses.map(w => [w.id, named(w)]) }]} />}
    </>
  )
}

function Sheet({ id }: { id: number }) {
  const { t, items, meta, named, num, unit, can, lang, reloadItems } = useApp()
  const places = usePlaces()
  const { data, error, reload } = useData<CountSheet>(`/counts/${id}`)
  const [typed, setTyped] = useState<Record<number, string>>({})
  const [asking, setAsking] = useState<'finish' | 'cancel'>()
  const [adding, setAdding] = useState(false)
  const action = useAction()
  // What was typed wins until it is saved. Saved values come from the server.
  useEffect(() => setTyped({}), [data])
  if (!data) return <Loading error={error} />
  const open = !data.finishedOn && !data.cancelledOn && can('AdjustStock')
  const changed = data.lines.filter(l => typed[l.id] !== undefined && typed[l.id] !== String(l.counted ?? ''))
  const save = () => call('PUT', `/counts/${id}`, changed.map(l => ({ id: l.id, counted: typed[l.id] === '' ? null : Number(typed[l.id]) })))
  const warehouse = meta.warehouses.find(w => w.id === data.warehouseId)
  const missing = data.lines.filter(l => l.counted === null).length
  return (
    <>
      <p><a href="#/places/counts">{t('counts.all')}</a></p>
      <div className="title"><h2>{data.number} <small>{named(warehouse)}</small></h2><span className="buttons">
        <a href={`/api/counts/${id}/document.pdf?lang=${lang}`} target="_blank" rel="noreferrer">{t('counts.print')}</a>
        {open && <><button onClick={() => setAdding(true)}>{t('counts.add')}</button><button onClick={() => setAsking('cancel')}>{t('counts.cancel')}</button>
          <button disabled={!changed.length || action.busy} onClick={() => action.run(async () => { await save(); reload() })}>{t('save')}</button>
          <button className="primary" disabled={action.busy} onClick={() => action.run(async () => { if (changed.length) { await save(); reload() } setAsking('finish') })}>{t('counts.finish')}</button></>}</span></div>
      {open && <p className="muted">{t('counts.enterHint')}</p>}{action.problem}
      <Table head={[t('places.place'), t('product'), t('lots.title'), '#' + t('counts.expected'), '#' + t('counts.counted'), '#' + t('counts.difference')]}>
        {data.lines.map(l => {
          const value = typed[l.id] ?? String(l.counted ?? '')
          const difference = value === '' ? null : Number(value) - l.expected
          return <tr key={l.id}><td><b>{l.place || t('places.noShelf')}</b></td><td><ItemName id={l.itemId} /></td><td>{l.lot}</td><td className="n">{num(l.expected)} {unit(items.get(l.itemId)?.stockUnit ?? '')}</td>
            <td className="n">{open ? <input className="count" type="number" min={0} step={items.get(l.itemId)?.wholeUnits ? 1 : 'any'} aria-label={`${t('counts.counted')}: ${items.get(l.itemId)?.code} ${l.place} ${l.lot ?? ''}`} value={value} onChange={e => setTyped({ ...typed, [l.id]: e.target.value })} /> : l.counted === null ? '–' : num(l.counted)}<small>{l.countedBy}</small></td>
            <td className="n">{difference === null ? '–' : <b className={difference === 0 ? 'yes' : 'late'}>{difference > 0 && '+'}{num(difference)}</b>}</td></tr>
        })}
      </Table>
      {asking === 'finish' && <Confirm title={t('counts.finish')} text={t(missing ? 'counts.finishMissing' : 'counts.finishText', { n: missing })} submit={t('counts.finish')} run={() => call('POST', `/counts/${id}/finish`)} onClose={() => setAsking(undefined)} onDone={() => { setAsking(undefined); reload(); reloadItems() }} />}
      {asking === 'cancel' && <Confirm title={t('counts.cancel')} text={t('counts.cancelText')} submit={t('counts.cancel')} run={() => call('POST', `/counts/${id}/cancel`)} onClose={() => setAsking(undefined)} onDone={() => { setAsking(undefined); reload() }} />}
      {adding && <Found places={places.options(undefined, data.warehouseId)} onClose={() => setAdding(false)} save={async line => { if (changed.length) await save(); await call('POST', `/counts/${id}/lines`, line) }} onDone={() => { setAdding(false); reload() }} />}
    </>
  )
}

/** Something lies where the records know nothing about it. */
function Found({ places, onClose, onDone, save }: { places: [number | null, string][]; onClose: () => void; onDone: () => void; save: (line: object) => Promise<unknown> }) {
  const { t, items, named } = useApp()
  const [v, set] = useState({ itemId: 0, placeId: 0, lotId: null as number | null, counted: 1 })
  const tracked = items.get(v.itemId)?.tracking !== 'None'
  const { data: lots } = useData<Lot[]>(v.itemId && tracked ? `/lots?itemId=${v.itemId}` : null)
  return (
    <Dialog title={t('counts.add')} onClose={onClose}><p className="muted">{t('counts.addHint')}</p>
      <Form submit={t('save')} onSubmit={async () => { await save(v); onDone() }}>
        <Fields value={v} set={x => set(x.itemId === v.itemId ? x : { ...x, lotId: null })} fields={[
          { key: 'itemId', label: t('product'), options: [...items.values()].filter(i => i.active).map(i => [i.id, `${i.code} · ${named(i)}`]) }, { key: 'placeId', label: t('places.place'), options: places },
          { key: 'lotId', label: t('lots.title'), optional: true, options: [[null, '–'], ...(lots ?? []).filter(l => l.itemId === v.itemId).map((l): [number, string] => [l.id, l.number])], when: () => !!v.itemId && tracked },
          { key: 'counted', label: t('counts.counted'), type: 'number', step: items.get(v.itemId)?.wholeUnits ? 1 : undefined },
        ]} />
      </Form>
    </Dialog>
  )
}
