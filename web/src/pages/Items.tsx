import { useEffect, useState, type ReactNode } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { BomNode, Card, SupplierPart } from '../types'
import { CostLines, Dialog, Field, Form, ItemName, Loading, NumberInput, Picture, Table, useAction } from '../ui'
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
          <li key={i.id}><a href={`#/items/${i.id}`}><Picture id={i.id} /><b>{named(i)}</b><small>{i.code} · {t(i.type === 'Make' ? 'items.make' : 'items.buy')}</small>
            <span className={i.onHand < i.safetyStock ? 'late' : ''}>{num(i.onHand)} {unit(i.stockUnit)}</span></a></li>
        ))}
      </ul>
      {creating && <NewItem onClose={() => setCreating(false)} />}
    </>
  )
}

function NewItem({ onClose }: { onClose: () => void }) {
  const { t, meta, named, reloadItems } = useApp()
  const [v, set] = useState({ code: '', name: '', nameEn: '', type: 'Buy', departmentId: null as number | null, stockUnit: 'adet', wholeUnits: true, weightKg: 0, safetyStock: 0 })
  return (
    <Dialog title={t('items.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { const { id } = await call<{ id: number }>('POST', '/items', v); reloadItems(); location.hash = `#/items/${id}` }}>
        <Field label={t('code')}><input required value={v.code} onChange={e => set({ ...v, code: e.target.value })} /></Field>
        <Field label={t('name')}><input required value={v.name} onChange={e => set({ ...v, name: e.target.value })} /></Field>
        <Field label={t('nameEn')}><input value={v.nameEn} onChange={e => set({ ...v, nameEn: e.target.value })} /></Field>
        <Field label={t('items.type')}><select value={v.type} onChange={e => set({ ...v, type: e.target.value })}><option value="Buy">{t('items.buy')}</option><option value="Make">{t('items.make')}</option></select></Field>
        {v.type === 'Make' && <Field label={t('department')}><select required value={v.departmentId ?? ''} onChange={e => set({ ...v, departmentId: Number(e.target.value) })}><option value="" />{meta.departments.map(d => <option key={d.id} value={d.id}>{named(d)}</option>)}</select></Field>}
        <Field label={t('unit')}><input required value={v.stockUnit} onChange={e => set({ ...v, stockUnit: e.target.value })} /></Field>
        <Field label={t('items.weight')}><NumberInput value={v.weightKg} onChange={weightKg => set({ ...v, weightKg })} /></Field>
        <Field label={t('items.safety')}><NumberInput value={v.safetyStock} onChange={safetyStock => set({ ...v, safetyStock })} /></Field>
        <label className="check"><input type="checkbox" checked={v.wholeUnits} onChange={e => set({ ...v, wholeUnits: e.target.checked })} />{t('items.whole')}</label>
      </Form>
    </Dialog>
  )
}

function ItemCard({ id }: { id: number }) {
  const { t, items, named, num, unit, can, meta, date, dynamic } = useApp()
  const { data, error, reload } = useData<Card>(`/items/${id}/card`)
  const action = useAction()
  const item = items.get(id)
  if (!item || !data) return <Loading error={error} />
  const upload = (file: File | undefined) => file && action.run(async () => { await call('PUT', `/items/${id}/picture`, file); location.reload() })
  const department = meta.departments.find(d => d.id === item.departmentId)
  return (
    <>
      <p><a href="#/items">← {t('items.title')}</a></p>
      <div className="card-head">
        <div><Picture id={id} />{can('EditProducts') && <label className="upload">{t('items.picture')}<input type="file" accept="image/png,image/jpeg,image/webp" onChange={e => upload(e.target.files?.[0])} /></label>}</div>
        <div><h1>{named(item)}</h1>
          <dl>
            <div><dt>{t('code')}</dt><dd>{item.code}</dd></div>
            <div><dt>{t('items.type')}</dt><dd>{t(item.type === 'Make' ? 'items.make' : 'items.buy')}</dd></div>
            {department && <div><dt>{t('department')}</dt><dd>{named(department)}</dd></div>}
            <div><dt>{t('items.onHand')}</dt><dd className={item.onHand < item.safetyStock ? 'late' : ''}>{num(item.onHand)} {unit(item.stockUnit)}</dd></div>
            <div><dt>{t('items.safety')}</dt><dd>{num(item.safetyStock)}</dd></div>
          </dl>{action.problem}</div>
      </div>
      {item.type === 'Make' ? <BomSection id={id} /> : <Suppliers id={id} parts={data.suppliers} onChange={reload} />}
      {data.usedIn.length > 0 && <><h2>{t('items.usedIn')}</h2><Table head={[t('product'), '#' + t('items.perParent')]}>{data.usedIn.map(u => <tr key={u.parentId}><td><ItemName id={u.parentId} /></td><td className="n">{num(u.quantity)} {unit(item.stockUnit)}</td></tr>)}</Table></>}
      <h2>{t('items.history')}</h2>
      <Table head={[t('date'), t('status'), t('order'), '#' + t('quantity'), t('name')]}>
        {data.movements.map((m, i) => <tr key={i}><td>{date(m.at.slice(0, 10))}</td><td>{dynamic('reason.' + m.reason)}</td><td>{m.reference}</td><td className="n">{m.quantity > 0 ? '+' : ''}{num(m.quantity)}</td><td>{m.createdBy}</td></tr>)}
      </Table>
    </>
  )
}

function BomSection({ id }: { id: number }) {
  const { t, items, named, num, money, unit, can } = useApp()
  const [quantity, setQuantity] = useState(1)
  const { data, error, reload } = useData<{ tree: BomNode; problem: string | null }>(quantity > 0 ? `/items/${id}/bom?quantity=${quantity}` : null)
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState<BomNode>()
  const [closed, setClosed] = useState<string[]>([])
  const action = useAction()
  if (!data) return <Loading error={error} />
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
        <td className="n buttons">{depth === 0 && can('EditProducts') && <><button onClick={() => setEditing(n)}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/bom-lines/${n.bomLineId}`); reload() })}>{t('remove')}</button></>}</td>
      </tr>)
    if (open) walk(n.components, depth + 1, key)
  })
  walk(data.tree.components, 0, '')
  return (
    <>
      <div className="title"><h2>{t('items.bom')}</h2><span className="inline"><Field label={t('items.bomFor')}><NumberInput value={quantity} onChange={setQuantity} /></Field>{can('EditProducts') && <button onClick={() => setAdding(true)}>{t('items.addPart')}</button>}</span></div>
      {data.problem && <p className="problem">{data.problem}</p>}
      {action.problem}
      <Table head={[t('items.part'), '#' + t('items.perParent'), '#' + t('items.scrap'), '#' + t('quantity'), '#' + t('items.onHand'), ...(costs ? ['#' + t('items.cost') + ' (TRY)'] : []), '']}>{rows}</Table>
      {data.tree.cost && <div className="narrow"><h3>{t('items.cost')}</h3><CostLines cost={data.tree.cost} quantity={data.tree.quantity} /></div>}
      {(adding || editing) && <BomLineForm parentId={id} line={editing} name={editing && named(editing)} onClose={() => { setAdding(false); setEditing(undefined) }} onDone={() => { setAdding(false); setEditing(undefined); reload() }} />}
    </>
  )
}

function BomLineForm({ parentId, line, name, onClose, onDone }: { parentId: number; line?: BomNode; name?: string; onClose: () => void; onDone: () => void }) {
  const { t, items, named } = useApp()
  const [v, set] = useState({ componentId: 0, quantity: line?.quantityPerParent ?? 1, scrapPct: line?.scrapPct ?? 0 })
  return (
    <Dialog title={name ?? t('items.addPart')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await (line ? call('PUT', `/bom-lines/${line.bomLineId}`, v) : call('POST', '/bom-lines', { parentId, ...v })); onDone() }}>
        {!line && <Field label={t('items.part')}><select required value={v.componentId || ''} onChange={e => set({ ...v, componentId: Number(e.target.value) })}><option value="" />{[...items.values()].filter(i => i.id !== parentId).map(i => <option key={i.id} value={i.id}>{i.code} · {named(i)}</option>)}</select></Field>}
        <Field label={t('items.perParent')}><NumberInput value={v.quantity} onChange={quantity => set({ ...v, quantity })} /></Field>
        <Field label={t('items.scrap')}><NumberInput value={v.scrapPct} max={100} onChange={scrapPct => set({ ...v, scrapPct })} /></Field>
      </Form>
    </Dialog>
  )
}

function Suppliers({ id, parts, onChange }: { id: number; parts: SupplierPart[]; onChange: () => void }) {
  const { t, meta, num, date, can, dynamic, items, unit } = useApp()
  const [adding, setAdding] = useState(false)
  const [pricing, setPricing] = useState<SupplierPart>()
  const [quantity, setQuantity] = useState(100)
  const [version, setVersion] = useState(0)
  const item = items.get(id)!
  const done = () => { setAdding(false); setPricing(undefined); setVersion(v => v + 1); onChange() }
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
              {seePrices && <td>{p.prices!.filter(x => !x.validTo || x.validTo > x.validFrom).map(x => <small key={x.id} className={x.validTo && x.validTo <= meta.today ? 'old' : ''}>{x.minQuantity > 0 && `${t('items.from', { n: num(x.minQuantity) })}: `}<b>{num(x.price, 4)} {x.currency}</b> / {unit(item.purchaseUnit)}, {date(x.validFrom)}{x.validTo ? ` – ${date(x.validTo)}` : ''}</small>)}</td>}
              <td>{can('EditProducts') && <button onClick={() => setPricing(p)}>{t('items.addPrice')}</button>}</td></tr>
          )
        })}
      </Table>
      {seePrices && parts.length > 0 && <><div className="title"><h3>{t('supply.compare')}</h3><Field label={t('quantity')}><NumberInput value={quantity} onChange={setQuantity} /></Field></div>
        <Options key={version} itemId={id} quantity={quantity} onUsed={onChange} /></>}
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
  const [v, set] = useState({ minQuantity: 0, price: 0, currency: part.prices?.[0]?.currency ?? 'TRY', validFrom: meta.today })
  return (
    <Dialog title={t('items.addPrice')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/supplier-parts/${part.id}/prices`, v); onDone() }}>
        <Field label={t('items.minFor')}><NumberInput value={v.minQuantity} onChange={minQuantity => set({ ...v, minQuantity })} /></Field>
        <Field label={t('price')}><NumberInput value={v.price} onChange={price => set({ ...v, price })} /></Field>
        <CurrencySelect value={v.currency} onChange={currency => set({ ...v, currency })} />
        <Field label={t('items.validFrom')}><input type="date" required value={v.validFrom} onChange={e => set({ ...v, validFrom: e.target.value })} /></Field>
      </Form>
    </Dialog>
  )
}

function AddSupplier({ id, onClose, onDone }: { id: number; onClose: () => void; onDone: () => void }) {
  const { t, meta, dynamic } = useApp()
  const [v, set] = useState({ supplierId: 0, routeId: 0, supplierItemCode: '', leadTimeDays: 7, minOrderQty: 0, lotSize: 0, dutyPct: 0, price: 0, currency: 'TRY' })
  const routes = meta.suppliers.find(s => s.id === v.supplierId)?.routes ?? []
  const number = (key: 'leadTimeDays' | 'minOrderQty' | 'lotSize' | 'dutyPct' | 'price', label: string, step: number | 'any' = 'any') => <Field label={label}><NumberInput value={v[key]} step={step} onChange={n => set({ ...v, [key]: n })} /></Field>
  return (
    <Dialog title={t('items.addSupplier')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/items/${id}/suppliers`, v); onDone() }}>
        <Field label={t('supplier')}><select required value={v.supplierId || ''} onChange={e => { const s = meta.suppliers.find(x => x.id === Number(e.target.value)); set({ ...v, supplierId: s?.id ?? 0, routeId: s?.routes[0]?.id ?? 0 }) }}><option value="" />{meta.suppliers.map(s => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></Field>
        <Field label={t('items.route')}><select required value={v.routeId || ''} onChange={e => set({ ...v, routeId: Number(e.target.value) })}>{routes.map(r => <option key={r.id} value={r.id}>{dynamic('mode.' + r.mode)} ({r.terms})</option>)}</select></Field>
        <Field label={t('items.supplierCode')}><input required value={v.supplierItemCode} onChange={e => set({ ...v, supplierItemCode: e.target.value })} /></Field>
        {number('leadTimeDays', t('items.lead'), 1)}{number('minOrderQty', t('items.min'))}{number('lotSize', t('items.lot'))}{number('dutyPct', t('items.duty'))}{number('price', t('price'))}
        <CurrencySelect value={v.currency} onChange={currency => set({ ...v, currency })} />
      </Form>
    </Dialog>
  )
}
