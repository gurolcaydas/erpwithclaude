import { useEffect, useState, type ReactNode } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { SalesPrices } from '../prices'
import { usePlaces } from '../places'
import type { BomNode, BomVersion, Card, Item, Lot, Step, StockSpot, SupplierPart } from '../types'
import { addDays, CostLines, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, Picture, RecordForm, Table, useAction } from '../ui'
import { Checks } from './Quality'
import { Options } from './Supply'

export function ItemsPage() {
  const [id, setId] = useState(() => Number(location.hash.split('/')[2]))
  useEffect(() => {
    const changed = () => setId(Number(location.hash.split('/')[2]))
    window.addEventListener('hashchange', changed)
    return () => window.removeEventListener('hashchange', changed)
  }, [])
  return id ? <ItemCard key={id} id={id} /> : <ItemList />
}

function ItemList() {
  const { t, items, named, num, unit, can, lang } = useApp()
  const [search, setSearch] = useState('')
  const [creating, setCreating] = useState(false)
  const fold = (s: string) => s.toLocaleLowerCase(lang)
  const list = [...items.values()].filter(i => fold(`${i.code} ${i.name} ${i.nameEn}`).includes(fold(search)))
  return (
    <>
      <div className="title"><h1>{t('items.title')}</h1>{can('EditProducts') && <button className="primary" onClick={() => setCreating(true)}>{t('items.new')}</button>}</div>
      <input className="search" type="search" aria-label={t('items.search')} placeholder={t('items.search')} value={search} onChange={e => setSearch(e.target.value)} />
      {list.length === 0 && <p className="muted">{t('none')}</p>}
      <ul className="cards">
        {list.map(i => (
          <li key={i.id}><a href={`#/items/${i.id}`}><Picture id={i.id} /><b>{named(i)}</b><small>{i.code} · {t(i.type === 'Make' ? 'items.make' : 'items.buy')}{!i.active && ` · ${t('inactive')}`}</small>
            <span className={i.onHand < i.safetyStock ? 'late' : ''}>{num(i.onHand)} {unit(i.stockUnit)}</span></a></li>
        ))}
      </ul>
      {creating && <ItemForm onClose={() => setCreating(false)} onDone={id => { location.hash = `#/items/${id}` }} />}
    </>
  )
}

const emptyItem = {
  code: '', name: '', nameEn: '', type: 'Buy', departmentId: null as number | null, stockUnit: 'adet', wholeUnits: true, weightKg: 0, safetyStock: 0,
  purchaseUnit: 'adet', purchaseToStock: 1, inboundDays: 1, jobLotSize: 0, vatPct: 20, customsCode: '', active: true, tracking: 'None', inspect: false, barcode: '', homePlaceId: null as number | null,
}

function ItemForm({ item, onClose, onDone }: { item?: Item; onClose: () => void; onDone: (id: number) => void }) {
  const { t, meta, named, unit, reloadItems } = useApp()
  const places = usePlaces()
  const buy = (v: typeof emptyItem) => v.type === 'Buy'
  const units = (current: string): [string, string][] => [...new Set([...meta.units, current])].map(u => [u, unit(u)])
  return (
    <RecordForm title={item ? named(item) : t('items.new')} start={item ? { ...item } as typeof emptyItem : emptyItem} onClose={onClose} onDone={() => {}}
      save={async v => { const body = { ...v, departmentId: buy(v) ? null : v.departmentId }; const id = item ? (await call('PUT', `/items/${item.id}`, body), item.id) : (await call<{ id: number }>('POST', '/items', body)).id; reloadItems(); onDone(id) }}
      fields={[
        { key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'type', label: t('items.type'), options: [['Buy', t('items.buy')], ['Make', t('items.make')]] },
        { key: 'departmentId', label: t('department'), options: meta.departments.filter(d => d.type === 'Production').map(d => [d.id, named(d)]), when: v => !buy(v) }, { key: 'stockUnit', label: t('unit'), options: units(item?.stockUnit ?? 'adet') },
        { key: 'purchaseUnit', label: t('items.purchaseUnit'), options: units(item?.purchaseUnit ?? 'adet'), when: buy }, { key: 'purchaseToStock', label: t('items.purchaseToStock'), type: 'number', hint: t('items.purchaseToStockHint'), when: buy },
        { key: 'inboundDays', label: t('items.inboundDays'), type: 'number', step: 1, hint: t('items.inboundHint'), when: buy }, { key: 'jobLotSize', label: t('items.jobLot'), type: 'number', hint: t('items.jobLotHint'), when: v => !buy(v) },
        { key: 'weightKg', label: t('items.weight'), type: 'number' }, { key: 'safetyStock', label: t('items.safety'), type: 'number' }, { key: 'homePlaceId', label: t('places.home'), optional: true, options: places.options('–'), hint: t('places.homeHint') }, { key: 'vatPct', label: t('vatPct'), type: 'number', max: 100, hint: t('items.vatHint') },
        { key: 'customsCode', label: t('items.customsCode'), optional: true, hint: t('items.customsHint') }, { key: 'barcode', label: t('items.barcode'), optional: true, hint: t('items.barcodeHint') },
        { key: 'tracking', label: t('items.tracking'), options: (['None', 'Lot', 'Serial'] as const).map(x => [x, t(`items.tracking.${x}`)]), hint: t('items.trackingHint') }, { key: 'inspect', label: t('items.inspect'), type: 'check' }, { key: 'wholeUnits', label: t('items.whole'), type: 'check' }, { key: 'active', label: t('active'), type: 'check' }]} />
  )
}

function ItemCard({ id }: { id: number }) {
  const { t, items, named, num, unit, can, meta, date, dynamic, reloadItems, lang } = useApp()
  const { data, error, reload } = useData<Card>(`/items/${id}/card`)
  const action = useAction()
  const places = usePlaces()
  const [editing, setEditing] = useState(false)
  const [counting, setCounting] = useState(false)
  const item = items.get(id)
  if (!item || !data) return <Loading error={error} />
  const upload = (file: File | undefined) => file && action.run(async () => { await call('PUT', `/items/${id}/picture`, file); location.reload() })
  const department = meta.departments.find(d => d.id === item.departmentId)
  return (
    <>
      <p><a href="#/items">← {t('items.title')}</a></p>
      <div className="card-head">
        <div><Picture id={id} />{can('EditProducts') && <label className="upload">{t('items.picture')}<input type="file" accept="image/png,image/jpeg,image/webp" onChange={e => upload(e.target.files?.[0])} /></label>}</div>
        <div><div className="title"><h1>{named(item)}</h1><span className="buttons"><a href={`/api/labels.pdf?itemId=${id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a>{can('AdjustStock') && <button onClick={() => setCounting(true)}>{t('items.count')}</button>}{can('EditProducts') && <button onClick={() => setEditing(true)}>{t('edit')}</button>}</span></div>
          <dl>
            <div><dt>{t('code')}</dt><dd>{item.code}</dd></div>
            <div><dt>{t('items.type')}</dt><dd>{t(item.type === 'Make' ? 'items.make' : 'items.buy')}</dd></div>
            {department && <div><dt>{t('department')}</dt><dd>{named(department)}</dd></div>}
            <div><dt>{t('items.onHand')}</dt><dd className={item.onHand < item.safetyStock ? 'late' : ''}>{num(item.onHand)} {unit(item.stockUnit)}</dd></div>
            {item.onHold > 0 && <div><dt>{t('quality.onHold')}</dt><dd><a href="#/quality">{num(item.onHold)} {unit(item.stockUnit)}</a></dd></div>}
            {item.tracking !== 'None' && <div><dt>{t('items.tracking')}</dt><dd>{t(`items.tracking.${item.tracking}`)}</dd></div>}
            {item.homePlaceId && <div><dt>{t('places.home')}</dt><dd>{places.name(item.homePlaceId)}</dd></div>}
            <div><dt>{t('items.safety')}</dt><dd>{num(item.safetyStock)}</dd></div>
            <div><dt>{t('vatPct')}</dt><dd>{num(item.vatPct)}</dd></div>
            {item.customsCode && <div><dt>{t('items.customsCode')}</dt><dd>{item.customsCode}</dd></div>}
            {!item.active && <div><dt>{t('status')}</dt><dd className="late">{t('inactive')}</dd></div>}
          </dl>{action.problem}</div>
      </div>
      {item.type === 'Make' ? <><BomSection id={id} /><Steps id={id} steps={data.steps} onChange={reload} /></> : <Suppliers id={id} parts={data.suppliers} onChange={reload} />}
      {can('ViewCosts') && <SalesPrices itemId={id} />}
      {(item.inspect || data.checks.length > 0) && <Checks itemId={id} checks={data.checks} onChange={reload} />}
      {data.usedIn.length > 0 && <><h2>{t('items.usedIn')}</h2><Table head={[t('product'), '#' + t('items.perParent')]}>{data.usedIn.map(u => <tr key={u.parentId}><td><ItemName id={u.parentId} /></td><td className="n">{num(u.quantity)} {unit(item.stockUnit)}</td></tr>)}</Table></>}
      {data.places.length > 0 && <><h2>{t('places.where')}</h2><Table head={[t('places.place'), '#' + t('quantity')]}>{data.places.map(p => <tr key={p.placeId}><td>{places.name(p.placeId)}</td><td className="n">{num(p.quantity)} {unit(item.stockUnit)}{p.lots > 0 && <small>{t('places.numbers', { n: p.lots })}</small>}</td></tr>)}</Table></>}
      <h2>{t('items.history')}</h2>
      <Table head={[t('date'), t('status'), t('order'), t('places.place'), '#' + t('quantity'), t('name')]}>
        {data.movements.map((m, i) => <tr key={i}><td>{date(m.at.slice(0, 10))}</td><td>{dynamic('reason.' + m.reason)}</td><td>{m.reference}{m.lot && <small>{m.lot}</small>}</td><td>{places.name(m.placeId)}</td><td className="n">{m.quantity > 0 ? '+' : ''}{num(m.quantity)}</td><td>{m.createdBy}</td></tr>)}
      </Table>
      {editing && <ItemForm item={item} onClose={() => setEditing(false)} onDone={() => { setEditing(false); reload() }} />}
      {counting && <Count item={item} onClose={() => setCounting(false)} onDone={() => { setCounting(false); reload(); reloadItems() }} />}
    </>
  )
}

function Count({ item, onClose, onDone }: { item: Item; onClose: () => void; onDone: () => void }) {
  const { t, named, unit, num } = useApp()
  const { data: lots } = useData<Lot[]>(item.tracking === 'None' ? null : `/lots?itemId=${item.id}`)
  const [v, set] = useState({ placeId: null as number | null, lotId: null as number | null, counted: item.onHand, reason: '' })
  const { data: spots } = useData<StockSpot[]>('/stock-places')
  const places = usePlaces()
  const there = (x: { placeId: number | null; lotId: number | null }) => (spots ?? []).filter(s => s.itemId === item.id && (!x.placeId || s.placeId === x.placeId) && (!x.lotId || s.lotId === x.lotId)).reduce((sum, s) => sum + s.quantity, 0)
  return (
    <Dialog title={`${t('items.count')}: ${named(item)}`} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/items/${item.id}/count`, v); onDone() }}>
        <Fields value={v} set={x => set(x.lotId === v.lotId && x.placeId === v.placeId ? x : { ...x, counted: there(x) })} fields={[
          { key: 'placeId', label: t('places.place'), optional: true, options: places.options(t('places.everywhere')) },
          { key: 'lotId', label: t('lots.number'), optional: true, options: [[null, t('lots.all')], ...(lots ?? []).map((l): [number, string] => [l.id, `${l.number} (${num(l.onHand)})`])], when: () => item.tracking !== 'None' },
          { key: 'counted', label: `${t('items.counted')} (${unit(item.stockUnit)})`, type: 'number', hint: t('items.countHint') }, { key: 'reason', label: t('supply.reason') }]} />
      </Form>
    </Dialog>
  )
}

/** The places a job passes through, in order. Each step becomes a sub-job. */
function Steps({ id, steps, onChange }: { id: number; steps: Step[]; onChange: () => void }) {
  const { t, meta, named, num, can } = useApp()
  const [editing, setEditing] = useState<Omit<Step, 'id'> & { id?: number }>()
  const action = useAction()
  const prices = can('ViewCosts')
  const inside = (v: { workCenterId: number | null }) => !!v.workCenterId
  return (
    <>
      <div className="title"><h2>{t('items.steps')}</h2>{can('EditProducts') && <button onClick={() => setEditing({ sequence: (steps.at(-1)?.sequence ?? 0) + 10, name: '', nameEn: '', workCenterId: meta.workCenters[0]?.id ?? null, setupHours: 0, runHoursPerUnit: 0, subcontractPriceTry: 0, subcontractDays: 0, supplierId: null })}>{t('items.addStep')}</button>}</div>
      <p className="muted">{t('items.stepsHint')}</p>
      {action.problem}
      <Table head={['#' + t('items.stepNumber'), t('name'), t('jobs.workCenter'), '#' + t('items.setup'), '#' + t('items.run'), '']}>
        {steps.map(s => <tr key={s.id}><td className="n">{s.sequence}</td><td>{named(s)}</td><td>{s.workCenterId ? named(meta.workCenters.find(w => w.id === s.workCenterId)) : <>{meta.suppliers.find(x => x.id === s.supplierId)?.name ?? t('jobs.outside')}<small>{s.subcontractDays} {t('days')}{prices && `, ${num(s.subcontractPriceTry ?? 0)} TRY / ${t('items.piece')}`}</small></>}</td>
          <td className="n">{s.workCenterId ? num(s.setupHours) : ''}</td><td className="n">{s.workCenterId ? num(s.runHoursPerUnit, 4) : ''}</td>
          <td className="n buttons">{can('EditProducts') && <><button onClick={() => setEditing(s)}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/steps/${s.id}`); onChange() })}>{t('delete')}</button></>}</td></tr>)}
      </Table>
      {editing && <RecordForm title={editing.id ? named(editing) : t('items.addStep')} start={editing} onClose={() => setEditing(undefined)} onDone={() => { setEditing(undefined); onChange() }} save={v => editing.id ? call('PUT', `/steps/${editing.id}`, v) : call('POST', `/items/${id}/steps`, v)}
        fields={[{ key: 'sequence', label: t('items.stepNumber'), type: 'number', step: 1, hint: t('items.stepNumberHint') }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true },
          { key: 'workCenterId', label: t('jobs.workCenter'), optional: true, options: [[null, t('jobs.outside')], ...meta.workCenters.map((w): [number, string] => [w.id, named(w)])] },
          { key: 'setupHours', label: t('items.setup'), type: 'number', when: inside }, { key: 'runHoursPerUnit', label: t('items.run'), type: 'number', when: inside },
          { key: 'supplierId', label: t('jobs.outside'), optional: true, options: [[null, '–'], ...meta.suppliers.filter(x => x.active || x.id === editing.supplierId).map((x): [number, string] => [x.id, x.name])], when: v => !inside(v) },
          { key: 'subcontractPriceTry', label: t('items.subPrice'), type: 'number', when: v => !inside(v) }, { key: 'subcontractDays', label: t('items.subDays'), type: 'number', step: 1, when: v => !inside(v) }]} />}
    </>
  )
}

function BomSection({ id }: { id: number }) {
  const { t, items, named, num, money, unit, can, date } = useApp()
  const [quantity, setQuantity] = useState(1)
  const versions = useData<BomVersion[]>(`/items/${id}/bom-versions`)
  const [chosen, setChosen] = useState<number | null>(null)
  const version = versions.data?.find(v => (chosen ? v.id === chosen : v.current)) ?? versions.data?.at(-1)
  const { data, error, reload } = useData<{ tree: BomNode; problem: string | null }>(quantity > 0 ? `/items/${id}/bom?quantity=${quantity}${chosen ? `&versionId=${chosen}` : ''}` : null)
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState<BomNode>()
  const [closed, setClosed] = useState<string[]>([])
  const action = useAction()
  if (!data || !versions.data) return <Loading error={error ?? versions.error} />
  // A list that was in use is copied into a new version by the server, so only an old one is closed.
  const editable = can('EditProducts') && (!version || version.current || version.canChange)
  const changed = (r?: { versionId: number }) => { if (r && chosen && r.versionId !== chosen) setChosen(null); versions.reload(); reload() }
  const costs = data.tree.cost !== null
  const rows: ReactNode[] = []
  const walk = (nodes: BomNode[], depth: number, path: string) => nodes.forEach(n => {
    const key = `${path}/${n.itemId}`
    const open = !closed.includes(key)
    rows.push(
      <tr key={key}>
        <td><span className="tree" style={{ paddingLeft: depth * 26 }}>
          {n.components.length > 0 ? <button className="toggle" aria-expanded={open} aria-label={n.code} onClick={() => setClosed(open ? [...closed, key] : closed.filter(c => c !== key))}>{open ? '−' : '+'}</button> : <i />}
          <ItemName id={n.itemId} /></span></td>
        <td className="n">{num(n.quantityPerParent, 4)} {unit(n.unit)}</td><td className="n">{n.scrapPct ? num(n.scrapPct) : ''}</td><td className="n">{num(n.quantity)} {unit(n.unit)}</td>
        <td className="n">{num(items.get(n.itemId)?.onHand ?? 0)}</td>
        {costs && <td className="n">{money(n.cost!.total)}</td>}
        <td className="n buttons">{depth === 0 && editable && <><button onClick={() => setEditing(n)}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { changed(await call<{ versionId: number }>('DELETE', `/bom-lines/${n.bomLineId}`)) })}>{t('remove')}</button></>}</td>
      </tr>)
    if (open) walk(n.components, depth + 1, key)
  })
  walk(data.tree.components, 0, '')
  return (
    <>
      <div className="title"><h2>{t('items.bom')}</h2><span className="inline">{versions.data.length > 1 && <Field label={t('versions.version')}><select value={version?.id} onChange={e => { const v = versions.data!.find(x => x.id === Number(e.target.value))!; setChosen(v.current ? null : v.id) }}>{versions.data.map(v => <option key={v.id} value={v.id}>{t('versions.n', { n: v.number })}{v.current && ` (${t('versions.current')})`}</option>)}</select></Field>}<Field label={t('items.bomFor')}><NumberInput value={quantity} onChange={setQuantity} /></Field>{editable && <button onClick={() => setAdding(true)}>{t('items.addPart')}</button>}</span></div>
      {version && !version.current && <p className="answer warn first">{t(version.lastDay ? 'versions.shownOld' : 'versions.shownNext', { n: version.number, d: date(version.validFrom), e: version.lastDay ? date(version.lastDay) : '' })}</p>}
      {editable && version?.current && !version.canChange && <p className="muted">{t('versions.editHint')}</p>}
      {data.problem && <p className="problem">{data.problem}</p>}
      {action.problem}
      <Table head={[t('items.part'), '#' + t('items.perParent'), '#' + t('items.scrap'), '#' + t('quantity'), '#' + t('items.onHand'), ...(costs ? ['#' + t('items.cost') + ' (TRY)'] : []), '']}>{rows}</Table>
      {data.tree.cost && <div className="narrow"><h3>{t('items.cost')}</h3><CostLines cost={data.tree.cost} quantity={data.tree.quantity} /></div>}
      {(adding || editing) && <BomLineForm parentId={id} versionId={version?.id} line={editing} name={editing && named(editing)} onClose={() => { setAdding(false); setEditing(undefined) }} onDone={r => { setAdding(false); setEditing(undefined); changed(r) }} />}
      <Versions itemId={id} versions={versions.data} onChange={() => { setChosen(null); versions.reload(); reload() }} />
    </>
  )
}

function BomLineForm({ parentId, versionId, line, name, onClose, onDone }: { parentId: number; versionId?: number; line?: BomNode; name?: string; onClose: () => void; onDone: (r: { versionId: number }) => void }) {
  const { t, items, named } = useApp()
  const [v, set] = useState({ componentId: 0, quantity: line?.quantityPerParent ?? 1, scrapPct: line?.scrapPct ?? 0 })
  return (
    <Dialog title={name ?? t('items.addPart')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => onDone(await (line ? call<{ versionId: number }>('PUT', `/bom-lines/${line.bomLineId}`, v) : call<{ versionId: number }>('POST', '/bom-lines', { parentId, versionId, ...v })))}>
        {!line && <Field label={t('items.part')}><select required value={v.componentId || ''} onChange={e => set({ ...v, componentId: Number(e.target.value) })}><option value="" />{[...items.values()].filter(i => i.id !== parentId).map(i => <option key={i.id} value={i.id}>{i.code} · {named(i)}</option>)}</select></Field>}
        <Field label={t('items.perParent')}><NumberInput value={v.quantity} onChange={quantity => set({ ...v, quantity })} /></Field>
        <Field label={t('items.scrap')}><NumberInput value={v.scrapPct} max={100} onChange={scrapPct => set({ ...v, scrapPct })} /></Field>
      </Form>
    </Dialog>
  )
}

/** What changed from version to version, and the jobs made to each. */
function Versions({ itemId, versions, onChange }: { itemId: number; versions: BomVersion[]; onChange: () => void }) {
  const { t, meta, items, named, num, date, can, unit } = useApp()
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState<BomVersion>()
  const action = useAction()
  const manage = can('EditProducts')
  const done = () => { setAdding(false); setEditing(undefined); onChange() }
  const amount = (quantity: number | null, scrap: number | null, id: number) => (quantity === null ? '–' : `${num(quantity, 4)} ${unit(items.get(id)?.stockUnit ?? '')}${scrap ? ` + ${num(scrap)}%` : ''}`)
  return (
    <>
      <div className="title"><h3>{t('versions.title')}</h3>{manage && <button onClick={() => setAdding(true)}>{t('versions.new')}</button>}</div>
      {action.problem}
      <Table head={[t('versions.version'), t('prices.valid'), t('versions.changes'), t('versions.jobs'), '']}>
        {versions.map(v => <tr key={v.id}><td><b>{t('versions.n', { n: v.number })}</b> {v.current ? <span className="tag good">{t('versions.current')}</span> : v.validFrom > meta.today && <span className="tag warn">{t('versions.next')}</span>}{v.note && <small>{v.note}</small>}</td>
          <td>{v.lastDay && v.lastDay < v.validFrom ? t('versions.replaced') : <>{date(v.validFrom)} – {v.lastDay ? date(v.lastDay) : t('items.noEnd')}</>}<small>{v.createdBy !== '-' && v.createdBy}</small></td>
          <td>{v.changes.map(c => <small key={c.componentId}>{named(items.get(c.componentId))}: {amount(c.oldQuantity, c.oldScrap, c.componentId)} → <b>{amount(c.newQuantity, c.newScrap, c.componentId)}</b></small>)}</td>
          <td>{v.jobs.slice(0, 4).map(j => j.number).join(', ')}{v.jobs.length > 4 && ` +${v.jobs.length - 4}`}</td>
          <td className="n buttons">{manage && <><button onClick={() => setEditing(v)}>{t('edit')}</button>{v.canChange && versions.length > 1 && <button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/bom-versions/${v.id}`); onChange() })}>{t('delete')}</button>}</>}</td></tr>)}
      </Table>
      {adding && <RecordForm title={t('versions.new')} start={{ validFrom: addDays(meta.today, 1), note: '', copyFrom: null as number | null }} onClose={() => setAdding(false)} onDone={done} save={v => call('POST', `/items/${itemId}/bom-versions`, v)}
        fields={[{ key: 'validFrom', label: t('items.validFrom'), type: 'date', from: meta.today, hint: t('versions.fromHint') }, { key: 'note', label: t('versions.why') }, { key: 'copyFrom', label: t('versions.copy'), optional: true, options: [[null, t('versions.copyValid')], ...versions.map((v): [number, string] => [v.id, t('versions.n', { n: v.number })])] }]} />}
      {editing && <RecordForm title={t('versions.n', { n: editing.number })} start={editing} onClose={() => setEditing(undefined)} onDone={done} save={v => call('PUT', `/bom-versions/${v.id}`, v)}
        fields={[{ key: 'validFrom', label: t('items.validFrom'), type: 'date', from: meta.today, when: () => editing.canChange }, { key: 'note', label: t('versions.why'), optional: true }]} />}
    </>
  )
}

function Suppliers({ id, parts, onChange }: { id: number; parts: SupplierPart[]; onChange: () => void }) {
  const { t, meta, num, date, can, dynamic, items, unit } = useApp()
  const [adding, setAdding] = useState(false)
  const [pricing, setPricing] = useState<SupplierPart>()
  const [editing, setEditing] = useState<SupplierPart>()
  const [ending, setEnding] = useState<{ id: number; lastDay: string | null }>()
  const [quantity, setQuantity] = useState(100)
  const [version, setVersion] = useState(0)
  const item = items.get(id)!
  const done = () => { setAdding(false); setPricing(undefined); setEditing(undefined); setEnding(undefined); setVersion(v => v + 1); onChange() }
  const seePrices = can('ViewPurchasePrices')
  return (
    <>
      <div className="title"><h2>{t('items.suppliers')}</h2>{can('EditProducts') && <button onClick={() => setAdding(true)}>{t('items.addSupplier')}</button>}</div>
      <Table head={[t('supplier'), t('items.supplierCode'), '#' + t('items.lead'), t('items.transit'), '#' + t('items.min'), '#' + t('items.lot'), '#' + t('items.duty'), ...(seePrices ? [t('items.priceList')] : []), '']}>
        {parts.map(p => {
          const s = meta.suppliers.find(x => x.id === p.supplierId)!
          return (
            <tr key={p.id}><td><b>{s.name}</b><small>{s.code} · {s.city}, {s.country}</small>{p.preferred && <span className="tag good">{t('option.inPlan')}</span>}</td><td>{p.supplierItemCode}</td><td className="n">{p.leadTimeDays}</td>
              <td>{s.routes.map(r => <small key={r.id}>{dynamic('mode.' + r.mode)} ({r.terms}): {r.transitDays} + {r.customsDays}</small>)}</td>
              <td className="n">{num(p.minOrderQty)}</td><td className="n">{num(p.lotSize)}</td><td className="n">{num(p.dutyPct)}</td>
              {seePrices && <td>{p.prices!.filter(x => !x.validTo || x.validTo > x.validFrom).map(x => {
                const last = x.validTo && addDays(x.validTo, -1)
                const old = !!last && last < meta.today
                return <small key={x.id} className={old ? 'old' : ''}>{x.minQuantity > 0 && `${t('items.from', { n: num(x.minQuantity) })}: `}<b>{num(x.price, 4)} {x.currency}</b> / {unit(item.purchaseUnit)}, {date(x.validFrom)} – {last ? date(last) : t('items.noEnd')}
                  {last && !old && last <= addDays(meta.today, 30) && <span className="tag warn">{t('items.endsSoon')}</span>}{can('EditProducts') && !old && <button className="link" onClick={() => setEnding({ id: x.id, lastDay: last })}>{t('items.changeEnd')}</button>}</small>
              })}</td>}
              <td className="n buttons">{can('EditProducts') && <><button onClick={() => setEditing(p)}>{t('edit')}</button><button onClick={() => setPricing(p)}>{t('items.addPrice')}</button></>}</td></tr>
          )
        })}
      </Table>
      {seePrices && parts.length > 0 && <><div className="title"><h3>{t('supply.compare')}</h3><Field label={t('quantity')}><NumberInput value={quantity} onChange={setQuantity} /></Field></div>
        <Options key={version} itemId={id} quantity={quantity} onUsed={onChange} /></>}
      {editing && <RecordForm title={meta.suppliers.find(x => x.id === editing.supplierId)!.name} start={editing} onClose={() => setEditing(undefined)} onDone={done} save={v => call('PUT', `/supplier-parts/${editing.id}`, v)}
        fields={[{ key: 'supplierItemCode', label: t('items.supplierCode') }, { key: 'leadTimeDays', label: t('items.lead'), type: 'number', step: 1 }, { key: 'minOrderQty', label: t('items.min'), type: 'number' }, { key: 'lotSize', label: t('items.lot'), type: 'number' }, { key: 'dutyPct', label: t('items.duty'), type: 'number' }, { key: 'importVatPct', label: t('items.importVat'), type: 'number' }]} />}
      {ending && <RecordForm title={t('items.changeEnd')} start={ending} onClose={() => setEnding(undefined)} onDone={done} save={v => call('PUT', `/prices/${v.id}`, { lastDay: v.lastDay })} fields={[{ key: 'lastDay', label: t('items.lastDay'), type: 'date', optional: true, hint: t('items.lastDayHint') }]} />}
      {pricing && <AddPrice part={pricing} onClose={() => setPricing(undefined)} onDone={done} />}
      {adding && <AddSupplier id={id} onClose={() => setAdding(false)} onDone={done} />}
    </>
  )
}

function CurrencySelect({ value, onChange }: { value: string; onChange: (c: string) => void }) {
  const { t, meta } = useApp()
  return <Field label={t('currency')}><select value={value} onChange={e => onChange(e.target.value)}>{['TRY', ...meta.currencies].map(c => <option key={c}>{c}</option>)}</select></Field>
}

function AddPrice({ part, onClose, onDone }: { part: SupplierPart; onClose: () => void; onDone: () => void }) {
  const { t, meta } = useApp()
  const [v, set] = useState({ minQuantity: 0, price: 0, currency: part.prices?.[0]?.currency ?? 'TRY', validFrom: meta.today, lastDay: null as string | null })
  return (
    <Dialog title={t('items.addPrice')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/supplier-parts/${part.id}/prices`, v); onDone() }}>
        <Field label={t('items.minFor')}><NumberInput value={v.minQuantity} onChange={minQuantity => set({ ...v, minQuantity })} /></Field>
        <Field label={t('price')}><NumberInput value={v.price} onChange={price => set({ ...v, price })} /></Field>
        <CurrencySelect value={v.currency} onChange={currency => set({ ...v, currency })} />
        <Field label={t('items.validFrom')}><input type="date" required value={v.validFrom} onChange={e => set({ ...v, validFrom: e.target.value })} /></Field>
        <Field label={t('items.lastDay')} hint={t('items.lastDayHint')}><input type="date" min={v.validFrom} value={v.lastDay ?? ''} onChange={e => set({ ...v, lastDay: e.target.value || null })} /></Field>
      </Form>
    </Dialog>
  )
}

function AddSupplier({ id, onClose, onDone }: { id: number; onClose: () => void; onDone: () => void }) {
  const { t, meta, dynamic } = useApp()
  const [v, set] = useState({ supplierId: 0, routeId: 0, supplierItemCode: '', leadTimeDays: 7, minOrderQty: 0, lotSize: 0, dutyPct: 0, price: 0, currency: 'TRY', lastDay: null as string | null })
  const routes = meta.suppliers.find(s => s.id === v.supplierId)?.routes ?? []
  const number = (key: 'leadTimeDays' | 'minOrderQty' | 'lotSize' | 'dutyPct' | 'price', label: string, step: number | 'any' = 'any') => <Field label={label}><NumberInput value={v[key]} step={step} onChange={n => set({ ...v, [key]: n })} /></Field>
  return (
    <Dialog title={t('items.addSupplier')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/items/${id}/suppliers`, v); onDone() }}>
        <Field label={t('supplier')}><select required value={v.supplierId || ''} onChange={e => { const s = meta.suppliers.find(x => x.id === Number(e.target.value)); set({ ...v, supplierId: s?.id ?? 0, routeId: s?.routes[0]?.id ?? 0 }) }}><option value="" />{meta.suppliers.filter(s => s.active).map(s => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></Field>
        <Field label={t('items.route')}><select required value={v.routeId || ''} onChange={e => set({ ...v, routeId: Number(e.target.value) })}>{routes.map(r => <option key={r.id} value={r.id}>{dynamic('mode.' + r.mode)} ({r.terms})</option>)}</select></Field>
        <Field label={t('items.supplierCode')}><input required value={v.supplierItemCode} onChange={e => set({ ...v, supplierItemCode: e.target.value })} /></Field>
        {number('leadTimeDays', t('items.lead'), 1)}{number('minOrderQty', t('items.min'))}{number('lotSize', t('items.lot'))}{number('dutyPct', t('items.duty'))}{number('price', t('price'))}
        <CurrencySelect value={v.currency} onChange={currency => set({ ...v, currency })} />
        <Field label={t('items.lastDay')} hint={t('items.lastDayHint')}><input type="date" min={meta.today} value={v.lastDay ?? ''} onChange={e => set({ ...v, lastDay: e.target.value || null })} /></Field>
      </Form>
    </Dialog>
  )
}
