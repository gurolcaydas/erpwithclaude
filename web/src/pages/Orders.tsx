import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { PriceHint } from '../prices'
import { LotPicker } from '../scan'
import { allTerms, type Charge, type Item, type Lot, type Order, type OrderPlan, type PlanResponse, type Terms } from '../types'
import { CostLines, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, Table, type FieldSpec } from '../ui'

export function Cause({ order }: { order: OrderPlan }) {
  const { dynamic } = useApp()
  if (!order.cause) return null
  return <small className="cause">{dynamic('cause.' + order.cause.reason)}: {order.cause.reference}<br />{order.cause.path.join(' › ')}</small>
}

export function OrdersPage() {
  const { t, date, money, num, percent, price, can, reloadItems } = useApp()
  const { data, error, reload } = useData<PlanResponse>('/plan')
  const all = useData<Order[]>('/orders')
  const [editing, setEditing] = useState<Order | 'new'>()
  const [shown, setShown] = useState<OrderPlan>()
  const [cancelling, setCancelling] = useState<Order>()
  const [shipping, setShipping] = useState<Order>()
  if (!data || !all.data) return <Loading error={error ?? all.error} />
  const costs = can('ViewCosts')
  const orders = all.data
  const closed = orders.filter(o => o.deliveredOn || o.cancelledOn)
  const close = () => { setEditing(undefined); setCancelling(undefined); setShipping(undefined) }
  const done = () => { close(); reload(); all.reload(); reloadItems() }
  return (
    <>
      <div className="title"><h1>{t('orders.title')}</h1>{can('CreateOrders') && <button className="primary" onClick={() => setEditing('new')}>{t('orders.new')}</button>}</div>
      <Table head={[t('order'), t('product'), '#' + t('quantity'), t('orders.promised'), t('orders.expected'), t('status'), ...(costs ? ['#' + t('orders.margin') + ' (TRY)'] : []), '']}>
        {data.plan.orders.map(o => {
          const order = orders.find(x => x.id === o.orderId)
          return (
            <tr key={o.orderId}>
              <td><b>{o.number}</b><small>{o.customer}</small>{order?.quote && <small>{order.quote}</small>}</td>
              <td><ItemName id={o.itemId} /></td>
              <td className="n">{num(o.quantity)}{order && order.deliveredQuantity > 0 && <small>{t('orders.deliveredOf', { n: num(order.deliveredQuantity), m: num(order.quantity) })}</small>}</td>
              <td>{date(o.promisedDate)}</td>
              <td>{date(o.expectedDate)}</td>
              <td>{o.daysLate > 0 ? <span className="tag bad">{t('orders.late', { n: o.daysLate })}</span> : <span className="tag good">{t('orders.onTime')}</span>}<Cause order={o} />{order?.cancellations.map(c => <small key={c.id}>{t('orders.cancelledPart', { n: num(c.quantity) })}: {c.reason}</small>)}{order?.deliveries.map(d => <small key={d.number}>{d.number}: {num(d.quantity)}, {date(d.issuedAt.slice(0, 10))}</small>)}</td>
              {costs && <td className="n">{o.marginTry === null ? <small className="problem">{o.costProblem}</small> : <button className="link" onClick={() => setShown(o)}>{money(o.marginTry)}<small>{percent((o.marginPct ?? 0) / 100)}</small></button>}</td>}
              <td className="n buttons">{order && <>
                {can('CreateOrders') && <><button onClick={() => setEditing(order)}>{t('edit')}</button><button onClick={() => setCancelling(order)}>{t('orders.cancel')}</button></>}
                {can('DeliverOrders') && <button onClick={() => setShipping(order)}>{t('orders.deliver')}</button>}</>}</td>
            </tr>
          )
        })}
      </Table>
      {closed.length > 0 && <><h2>{t('orders.closed')}</h2>
        <Table head={[t('order'), t('product'), '#' + t('quantity'), t('status'), t('orders.cancellations')]}>
          {closed.map(o => <tr key={o.id}><td><b>{o.number}</b><small>{o.customer}</small></td><td><ItemName id={o.itemId} /></td><td className="n">{num(o.quantity)}</td>
            <td><span className={`tag ${o.deliveredOn ? 'good' : 'bad'}`}>{t(o.deliveredOn ? 'orders.shipped' : 'orders.cancelled')}</span><small>{date((o.deliveredOn ?? o.cancelledOn)!)}</small>{o.deliveries.length > 1 && <small>{t('orders.inParts', { n: o.deliveries.length })}</small>}</td>
            <td>{o.cancellations.map(c => <small key={c.id}>{date(c.date)}, {num(c.quantity)}: {c.reason} ({c.createdBy}){c.charges && c.charges.length > 0 && <>, {t('orders.charged')} {price(c.charges.reduce((sum, x) => sum + x.quantity * x.unitPrice, 0))} {o.currency}</>}</small>)}</td></tr>)}
        </Table></>}
      {editing && <OrderForm order={editing === 'new' ? undefined : editing} onClose={close} onDone={done} />}
      {cancelling && <CancelOrder order={cancelling} onClose={close} onDone={done} />}
      {shipping && <Ship order={shipping} onClose={close} onDone={done} />}
      {shown && <Dialog title={t('orders.costOf', { n: shown.number })} onClose={() => setShown(undefined)}><Margin order={shown} /></Dialog>}
    </>
  )
}

function Margin({ order: o }: { order: OrderPlan }) {
  const { t, money } = useApp()
  const s = o.sellingCost!
  const deductions: [string, number][] = [
    [t('sell.origin'), s.origin], [t('sell.freight'), s.freight], [t('sell.insurance'), s.insurance], [t('sell.importDuty'), s.importDuty],
    [t('sell.importFees'), s.importFees], [t('sell.penalty'), o.latePenaltyTry ?? 0], [t('sell.extra'), o.extraCostTry],
  ]
  return (
    <>
      <CostLines cost={o.cost!} quantity={o.quantity} />
      <table className="lines"><tbody>
        <tr><td>{t('orders.revenue')}</td><td className="n">{money(o.revenueTry!)}</td></tr>
        <tr><td>{t('items.cost')}</td><td className="n">−{money(o.cost!.total)}</td></tr>
        {deductions.filter(d => d[1] !== 0).map(([label, value]) => <tr key={label}><td>{label}</td><td className="n">−{money(value)}</td></tr>)}
        <tr className="sum"><td>{t('orders.margin')} (TRY)</td><td className="n">{money(o.marginTry!)}</td></tr>
      </tbody></table>
    </>
  )
}

/** Fields that a quote and an order share. */
export function useSaleFields() {
  const { t, meta } = useApp()
  type Costs = { originCharges: number; freight: number; insurance: number; importDutyPct: number; importFees: number }
  return {
    customers: (current: number): [number, string][] => meta.customers.filter(c => c.active || c.id === current).map(c => [c.id, `${c.name} (${c.country})`]),
    currencies: ['TRY', ...meta.currencies].map((c): [string, string] => [c, c]),
    terms: allTerms.map((x): [string, string] => [x, x]),
    costs: [
      { key: 'originCharges', label: t('sell.origin'), type: 'number' }, { key: 'freight', label: t('sell.freight'), type: 'number' }, { key: 'insurance', label: t('sell.insurance'), type: 'number' },
      { key: 'importDutyPct', label: t('sell.importDutyPct'), type: 'number' }, { key: 'importFees', label: t('sell.importFees'), type: 'number' }] as FieldSpec<Costs>[],
  }
}

/** Items that can be sold, own products first. */
export function useProducts() {
  const { items, named } = useApp()
  return (current: number): [number, string][] => [...items.values()].filter(i => i.active || i.id === current).sort((a: Item, b: Item) => Number(b.type === 'Make') - Number(a.type === 'Make')).map(i => [i.id, `${i.code} · ${named(i)}`])
}

const emptyOrder = {
  customerId: 0, itemId: 0, quantity: 10, unitPrice: 0, currency: 'TRY', requestedDate: '', promisedDate: null as string | null, deliveryDays: 2, terms: 'EXW' as Terms,
  penaltyPctPerDay: 0, penaltyCapPct: 0, originCharges: 0, freight: 0, insurance: 0, importDutyPct: 0, importFees: 0,
}

function OrderForm({ order, onClose, onDone }: { order?: Order; onClose: () => void; onDone: () => void }) {
  const { t, meta } = useApp()
  const sale = useSaleFields()
  const products = useProducts()
  const [o, set] = useState(order ? { ...order, unitPrice: order.unitPrice ?? 0, promisedDate: order.promisedDate as string | null } : emptyOrder)
  const [typed, setTyped] = useState(!!order)
  const change = (next: typeof emptyOrder) => {
    if (next.unitPrice !== o.unitPrice) setTyped(true)
    // A customer has a usual currency, but an agreed order keeps its own.
    set(!order && next.customerId !== o.customerId ? { ...o, ...next, currency: meta.customers.find(c => c.id === next.customerId)?.currency ?? next.currency } : { ...o, ...next })
  }
  const fields: FieldSpec<typeof emptyOrder>[] = [
    { key: 'customerId', label: t('customer'), options: sale.customers(o.customerId) }, { key: 'itemId', label: t('product'), options: products(o.itemId) },
    { key: 'quantity', label: t('quantity'), type: 'number', hint: order && t('orders.lowerHint') }, { key: 'unitPrice', label: t('orders.unitPrice'), type: 'number' }, { key: 'currency', label: t('currency'), options: sale.currencies },
    { key: 'requestedDate', label: t('orders.requestedDate'), type: 'date', from: order ? undefined : meta.today }, { key: 'promisedDate', label: t('orders.promisedDate'), type: 'date', optional: true, hint: t('orders.promisedHint') },
    { key: 'deliveryDays', label: t('orders.deliveryDays'), type: 'number', step: 1 }, { key: 'terms', label: t('orders.terms'), options: sale.terms },
    { key: 'penaltyPctPerDay', label: t('orders.penalty'), type: 'number' }, { key: 'penaltyCapPct', label: t('orders.penaltyCap'), type: 'number', max: 100 },
  ]
  return (
    <Dialog title={order?.number ?? t('orders.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await (order ? call('PUT', `/orders/${order.id}`, o) : call('POST', '/orders', o)); onDone() }}>
        <Fields value={o} set={change} fields={fields} />
        <div className="full"><PriceHint itemId={o.itemId} customerId={o.customerId} quantity={o.quantity} currency={o.currency} price={o.unitPrice} typed={typed} onPrice={unitPrice => set(x => ({ ...x, unitPrice }))} /></div>
        <fieldset><legend>{t('orders.exportCosts')}</legend><p className="muted">{t('orders.exportHint')}</p>
          <div className="fields"><Fields value={o} set={v => set(v as typeof o)} fields={sale.costs as FieldSpec<typeof emptyOrder>[]} /></div></fieldset>
      </Form>
    </Dialog>
  )
}

interface Preview {
  currency: string; jobs: { id: number; number: string; itemId: number; quantity: number; madeFor: string; started: boolean; shared: boolean }[]
  parts: { itemId: number; code: string; name: string; nameEn: string; quantity: number; unit: string; unitPrice: number | null; vatPct: number; purchase: string; onTheWay: number; eta: string | null }[]
}

function CancelOrder({ order, onClose, onDone }: { order: Order; onClose: () => void; onDone: () => void }) {
  const { t, items } = useApp()
  const left = order.quantity - order.deliveredQuantity
  const [quantity, setQuantity] = useState(left)
  const valid = quantity > 0 && quantity <= left
  const { data, error } = useData<Preview>(valid ? `/orders/${order.id}/cancellation?quantity=${quantity}` : null)
  return (
    <Dialog wide title={`${t('orders.cancel')}: ${order.number}, ${order.customer}`} onClose={onClose}>
      <div className="fields"><Field label={t('orders.cancelQuantity')} hint={t('orders.cancelHint')}><NumberInput value={quantity} max={left} step={items.get(order.itemId)?.wholeUnits ? 1 : 'any'} onChange={setQuantity} /></Field></div>
      {!valid ? null : data ? <CancelDetails key={quantity} order={order} quantity={quantity} preview={data} onDone={onDone} /> : <Loading error={error} />}
    </Dialog>
  )
}

function CancelDetails({ order, quantity, preview, onDone }: { order: Order; quantity: number; preview: Preview; onDone: () => void }) {
  const { t, num, named, date, items, unit } = useApp()
  const [reason, setReason] = useState('')
  const [stop, setStop] = useState(() => (quantity === order.quantity - order.deliveredQuantity ? preview.jobs.filter(j => !j.started && !j.shared).map(j => j.id) : []))
  const [charges, setCharges] = useState<Charge[]>(() => preview.parts.map(p => ({ code: p.code, name: named(p), quantity: p.quantity, unit: p.unit, unitPrice: p.unitPrice ?? 0, vatPct: p.vatPct })))
  return (
    <Form submit={t('orders.cancel')} onSubmit={async () => { await call('POST', `/orders/${order.id}/cancel`, { quantity, reason, stopJobs: stop, charges }); onDone() }}>
      <Field label={t('supply.reason')}><input required value={reason} onChange={e => setReason(e.target.value)} /></Field>
      <div className="full">
        <h3>{t('orders.stopJobs')}</h3>
        {preview.jobs.length === 0 ? <p className="muted">{t('orders.noJobs')}</p> : preview.jobs.map(j => (
          <label key={j.id} className="check"><input type="checkbox" disabled={j.started} checked={stop.includes(j.id)} onChange={e => setStop(e.target.checked ? [...stop, j.id] : stop.filter(x => x !== j.id))} />
            {j.number} · {named(items.get(j.itemId))} · {num(j.quantity)}<small>{j.started ? t('orders.jobStarted') : j.shared ? t('orders.jobShared', { n: j.madeFor }) : ''}</small></label>))}
        <h3>{t('orders.charges')}</h3>
        <p className="muted">{t('orders.chargesHint')}</p>
        {preview.parts.filter(p => p.onTheWay > 0).map(p => <p key={p.purchase + p.itemId} className="muted">{p.purchase}: {named(p)}, {t('orders.onTheWay', { n: `${num(p.onTheWay)} ${unit(p.unit)}` })}{p.eta && ` (${date(p.eta)})`}</p>)}
        <ChargeTable charges={charges} set={setCharges} currency={preview.currency} />
      </div>
    </Form>
  )
}

export function ChargeTable({ charges, set, currency }: { charges: Charge[]; set: (c: Charge[]) => void; currency: string }) {
  const { t, price, meta, unit } = useApp()
  const change = (i: number, c: Partial<Charge>) => set(charges.map((x, n) => (n === i ? { ...x, ...c } : x)))
  const net = charges.reduce((s, c) => s + c.quantity * c.unitPrice, 0)
  const vat = charges.reduce((s, c) => s + (c.quantity * c.unitPrice * c.vatPct) / 100, 0)
  return (
    <>
      <Table head={[t('name'), '#' + t('quantity'), t('unit'), `#${t('price')} (${currency})`, '#' + t('vatPct'), '#' + t('total'), '']}>
        {charges.map((c, i) => (
          <tr key={i} className="entry"><td><input required aria-label={t('name')} value={c.name} onChange={e => change(i, { name: e.target.value })} /></td>
            <td className="n"><NumberInput label={t('quantity')} value={c.quantity} onChange={quantity => change(i, { quantity })} /></td>
            <td><select aria-label={t('unit')} value={c.unit} onChange={e => change(i, { unit: e.target.value })}>{meta.units.map(u => <option key={u} value={u}>{unit(u)}</option>)}</select></td>
            <td className="n"><NumberInput label={t('price')} value={c.unitPrice} onChange={unitPrice => change(i, { unitPrice })} /></td><td className="n"><NumberInput label={t('vatPct')} value={c.vatPct} max={100} onChange={vatPct => change(i, { vatPct })} /></td>
            <td className="n">{price(c.quantity * c.unitPrice)}</td><td><button type="button" onClick={() => set(charges.filter((_, n) => n !== i))}>{t('remove')}</button></td></tr>))}
      </Table>
      <div className="title spaced"><button type="button" onClick={() => set([...charges, { code: '', name: '', quantity: 1, unit: 'adet', unitPrice: 0, vatPct: 20 }])}>{t('orders.addCharge')}</button>
        <span>{t('total')}: <b>{price(net)} {currency}</b> + {t('vat')} {price(vat)} {currency}</span></div>
    </>
  )
}

export function Ship({ order, onClose, onDone }: { order: Order; onClose: () => void; onDone: () => void }) {
  const { t, meta, num, named, items } = useApp()
  const now = new Date(Date.now() + 15 * 60000).toLocaleTimeString('sv-SE', { timeZone: 'Europe/Istanbul', hour: '2-digit', minute: '2-digit' })
  const left = order.quantity - order.deliveredQuantity
  const [v, set] = useState({ quantity: left, warehouseId: null as number | null, date: meta.today, time: now, carrierName: '', carrierTaxNumber: '', driverFirstName: '', driverLastName: '', driverId: '', plate: '', other: false, street: '', district: '', city: '', postalCode: '' })
  const other = (x: typeof v) => x.other
  const [lots, setLots] = useState<Lot[]>([])
  return (
    <Dialog title={`${t('orders.deliver')}: ${order.number}`} onClose={onClose}>
      <p>{order.customer}: {num(left)} × {named(items.get(order.itemId))}{order.deliveredQuantity > 0 && ` (${t('orders.deliveredOf', { n: num(order.deliveredQuantity), m: num(order.quantity) })})`}</p>
      <p className="muted">{t('ship.hint')}</p>
      <Form submit={t('orders.deliver')} onSubmit={async () => {
        const { date, time, other, street, district, city, postalCode, ...rest } = v
        await call('POST', `/orders/${order.id}/deliver`, { ...rest, leavesAt: `${date}T${time}:00`, deliverTo: other ? { street, district, city, postalCode } : null, lots: lots.map(l => l.id) })
        onDone()
      }}>
        <Fields value={v} set={set} fields={[
          { key: 'quantity', label: t('quantity'), type: 'number', max: left, step: items.get(order.itemId)?.wholeUnits ? 1 : undefined, hint: t('ship.quantityHint') },
          { key: 'warehouseId', label: t('places.warehouse'), optional: true, options: [[null, t('places.any')], ...meta.warehouses.filter(w => w.active).map((w): [number, string] => [w.id, named(w)])], when: () => meta.warehouses.filter(w => w.active).length > 1 },
          { key: 'date', label: t('ship.date'), type: 'date', from: meta.today }, { key: 'time', label: t('ship.time'), type: 'time' }, { key: 'plate', label: t('ship.plate') },
          { key: 'driverFirstName', label: t('ship.driverFirst') }, { key: 'driverLastName', label: t('ship.driverLast') }, { key: 'driverId', label: t('ship.driverId') },
          { key: 'carrierName', label: t('ship.carrier'), optional: true, hint: t('ship.carrierHint') }, { key: 'carrierTaxNumber', label: t('ship.carrierTax'), optional: true },
          { key: 'other', label: t('ship.other'), type: 'check' }, { key: 'street', label: t('customer.street'), when: other }, { key: 'district', label: t('customer.district'), when: other }, { key: 'city', label: t('city'), when: other }, { key: 'postalCode', label: t('customer.postalCode'), when: other }]} />
        {items.get(order.itemId)?.tracking !== 'None' && <LotPicker itemIds={[order.itemId]} value={lots} onChange={setLots} />}
      </Form>
    </Dialog>
  )
}
