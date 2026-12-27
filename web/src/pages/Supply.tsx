import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { Impact, Option, PlannedPurchase, PlanResponse, Purchase, RequestState, Shipment, SupplierPart } from '../types'
import { usePlaces } from '../places'
import { Confirm, Dialog, Field, Form, ItemName, Loading, NumberInput, Table, useAction } from '../ui'

/** The number the planner gives to what is bought for the sales forecast. */
export const FORECAST = 'FORECAST'
export const pegText = (pegs: { orderNumber: string | null }[], stock: string, forecast = '') => [...new Set(pegs.map(p => (p.orderNumber === FORECAST ? forecast : p.orderNumber ?? stock)))].filter(x => x).join(', ')

export function SupplyPage() {
  const { t, date, num, can, unit, items, dynamic, reloadItems } = useApp()
  const plan = useData<PlanResponse>('/plan')
  const purchases = useData<Purchase[]>('/purchases')
  const requests = useData<RequestState>('/purchase-requests')
  const [picked, setPicked] = useState<string[]>([])
  const [comparing, setComparing] = useState<PlannedPurchase>()
  const [moving, setMoving] = useState<Shipment>()
  const [receiving, setReceiving] = useState<{ shipment: Shipment; itemId: number }>()
  const [cancelling, setCancelling] = useState<Shipment>()
  const [mixed, setMixed] = useState(false)
  const action = useAction()
  if (!plan.data || !purchases.data) return <Loading error={plan.error ?? purchases.error} />
  const proposals = plan.data.plan.purchases
  const refresh = () => { plan.reload(); purchases.reload(); reloadItems(); setPicked([]); setComparing(undefined); setMoving(undefined); setReceiving(undefined); setCancelling(undefined); requests.reload() }

  const asked = (itemId: number) => requests.data?.requests.filter(r => ['Open', 'Waiting', 'Approved'].includes(r.status) && r.lines.some(l => l.itemId === itemId)).map(r => r.number) ?? []
  const together = (list: PlannedPurchase[]) => {
    const lines = new Map<number, { itemId: number; quantity: number; for: { orderNumber: string | null; quantity: number }[] }>()
    for (const p of list) {
      const old = lines.get(p.itemId)
      lines.set(p.itemId, { itemId: p.itemId, quantity: (old?.quantity ?? 0) + p.quantity, for: [...(old?.for ?? []), ...p.pegs] })
    }
    return [...lines.values()]
  }
  const chosen = () => proposals.filter(p => picked.includes(p.reference))
  // Asks for quotes instead of ordering from the price list.
  const request = () => action.run(async () => {
    const list = chosen()
    await call('POST', '/purchase-requests', { neededBy: list.map(p => p.available).sort()[0], reason: t('requests.fromPlan'), lines: together(list) })
    location.hash = '#/requests'
  })

  const order = async (list: PlannedPurchase[]) => {
    const parts = await Promise.all(list.map(async p => (await call<{ suppliers: SupplierPart[] }>('GET', `/items/${p.itemId}/card`)).suppliers.find(s => s.preferred)))
    const first = parts[0]
    if (!first || parts.some(p => p?.supplierId !== first.supplierId || p.preferredRouteId !== first.preferredRouteId)) throw new Mixed()
    await call('POST', '/purchases', { supplierId: first.supplierId, routeId: first.preferredRouteId, lines: together(list) })
    refresh()
  }
  const createPicked = () => action.run(async () => {
    setMixed(false)
    try { await order(chosen()) } catch (e) { if (e instanceof Mixed) setMixed(true); else throw e }
  })

  const isOpen = (po: Purchase) => po.lines.some(l => l.shipments.some(s => !s.arrivedOn && !s.cancelledOn))
  const openOrders = purchases.data.filter(isOpen)
  const finished = purchases.data.filter(po => !isOpen(po))
  const show = (po: Purchase) => (
    <section key={po.id} className="panel">
      <div className="title"><h3>{po.number} · {po.supplierName}<small>{date(po.orderDate)} · {dynamic('mode.' + po.mode)} · {po.terms}</small></h3><PurchaseFiles po={po} /></div>
      <Table head={[t('product'), t('items.supplierCode'), '#' + t('quantity'), '#' + t('supply.received'), t('supply.confirmed'), t('supply.eta'), '']}>
        {po.lines.flatMap(l => l.shipments.map(s => {
          const use = plan.data!.plan.shipments.find(x => x.shipmentId === s.id)
          return (
            <tr key={s.id}>
              <td><ItemName id={l.itemId} />{l.boughtFor && <small>{l.boughtFor}</small>}</td><td>{l.supplierItemCode}</td>
              <td className="n">{num(s.quantity)}</td><td className="n">{num(s.receivedQuantity)}</td>
              <td>{date(s.confirmedEta)}</td>
              <td>{s.cancelledOn ? <span className="tag bad">{t('supply.cancelled')}</span> : s.arrivedOn ? <span className="tag good">{t('supply.done')}</span> : <>
                <span className={s.eta > s.confirmedEta ? 'late' : ''}>{date(s.eta)}</span>
                {use && use.daysEarly > 0 && <small>{t('supply.early', { n: use.daysEarly })}</small>}
                {use && use.unassigned > 0 && <small>{t('supply.unassigned', { n: num(use.unassigned) })}</small>}
                {s.changes.map((c, i) => <small key={i}>{date(c.oldEta)} → {date(c.newEta)}: {c.reason} ({c.changedBy})</small>)}</>}</td>
              <td className="n buttons">{!s.arrivedOn && !s.cancelledOn && <>
                <button onClick={() => setMoving(s)}>{t('supply.changeEta')}</button>
                {can('ReceiveGoods') && <button onClick={() => setReceiving({ shipment: s, itemId: l.itemId })}>{t('supply.receive')}</button>}
                {can('CreatePurchases') && <button onClick={() => setCancelling(s)}>{t('supply.cancel')}</button>}</>}</td>
            </tr>
          )
        }))}
      </Table>
    </section>
  )
  return (
    <>
      <div className="title"><h1>{t('supply.title')}</h1></div>
      {can('ViewPurchasePrices') && <Expiring />}
      <div className="title"><h2>{t('supply.proposed')}</h2>
        <span className="buttons">{(can('RequestPurchases') || can('CreatePurchases')) && <button disabled={!picked.length || action.busy} onClick={request}>{t('requests.askSelected', { n: picked.length })}</button>}
          {can('CreatePurchases') && <button className="primary" disabled={!picked.length || action.busy} onClick={createPicked}>{t('supply.createSelected', { n: picked.length })}</button>}</span></div>
      <p className="muted">{t('supply.proposedHint')}</p>
      {mixed && <p className="problem" role="alert">{t('supply.oneSupplier')}</p>}
      {action.problem}
      <Table head={['', t('supply.orderBy'), t('product'), '#' + t('quantity'), t('supply.arrives'), t('for'), '']}>
        {proposals.map(p => (
          <tr key={p.reference}>
            <td>{(can('RequestPurchases') || can('CreatePurchases')) && <input type="checkbox" aria-label={p.itemCode} checked={picked.includes(p.reference)} onChange={e => setPicked(e.target.checked ? [...picked, p.reference] : picked.filter(x => x !== p.reference))} />}</td>
            <td>{p.urgent ? <span className="tag warn">{t('supply.today')}</span> : date(p.orderDate)}</td>
            <td><ItemName id={p.itemId} /></td>
            <td className="n">{num(p.quantity)} {unit(items.get(p.itemId)!.stockUnit)}</td>
            <td>{date(p.available)}</td>
            <td>{pegText(p.pegs, t('stock'))}{/* What is left of a lot bought for orders may cover some forecast too, but the order is not for it. */ p.pegs.length > 0 && p.pegs.every(x => x.orderNumber === FORECAST) && <span className="tag">{t('forecast.tag')}</span>}{asked(p.itemId).map(n => <small key={n}><a href="#/requests">{t('requests.already', { n })}</a></small>)}</td>
            <td className="n">{can('ViewPurchasePrices') && <button onClick={() => setComparing(p)}>{t('supply.compare')}</button>}</td>
          </tr>
        ))}
      </Table>

      <h2>{t('supply.open')}</h2>
      {openOrders.length ? openOrders.map(show) : <p className="muted">{t('none')}</p>}
      {finished.length > 0 && <details><summary>{t('supply.finished', { n: finished.length })}</summary>{finished.map(show)}</details>}
      {comparing && <Compare purchase={comparing} onClose={() => setComparing(undefined)} onDone={refresh} />}
      {moving && <MoveShipment shipment={moving} onClose={() => setMoving(undefined)} onDone={refresh} />}
      {cancelling && <Confirm title={`${t('supply.cancel')}: ${cancelling.reference}`} text={t('supply.cancelHint')} submit={t('supply.cancel')} run={() => call('POST', `/shipments/${cancelling.id}/cancel`)} onClose={() => setCancelling(undefined)} onDone={refresh} />}
      {receiving && <Receive {...receiving} onClose={() => setReceiving(undefined)} onDone={refresh} />}
    </>
  )
}

class Mixed extends Error {}

/** Price lists that end soon, so a new one can be asked for in time. */
function Expiring() {
  const { t, date, items, named, num } = useApp()
  const { data } = useData<{ id: number; itemId: number; supplier: string; minQuantity: number; lastDay: string; expired: boolean; preferred: boolean }[]>('/prices/expiring')
  if (!data?.length) return null
  return (
    <section className="answer warn first"><h2>{t('supply.expiring')}</h2>
      <ul>{data.map(p => <li key={p.id}><a href={`#/items/${p.itemId}`}>{named(items.get(p.itemId))}</a>, {p.supplier}{p.minQuantity > 0 && ` (${t('items.from', { n: num(p.minQuantity) })})`}: {t(p.expired ? 'supply.expiredOn' : 'supply.lastDay', { d: date(p.lastDay) })}</li>)}</ul></section>
  )
}

function PurchaseFiles({ po }: { po: Purchase }) {
  const { t, lang, can } = useApp()
  if (!can('ViewPurchasePrices')) return null
  const mail = `mailto:${po.email}?subject=${encodeURIComponent(po.number)}&body=${encodeURIComponent(t('supply.emailBody', { n: po.number }))}`
  return <span className="files"><a href={`/api/purchases/${po.id}/document.pdf?lang=${lang}`}>PDF</a><a href={`/api/purchases/${po.id}/document.docx?lang=${lang}`}>Word</a><a href={mail} title={t('supply.emailHint')}>{t('supply.email')}</a></span>
}

export function Options({ itemId, quantity, neededBy, onUsed }: { itemId: number; quantity: number; neededBy?: string; onUsed: () => void }) {
  const { t, num, money, date, dynamic, can, items, unit } = useApp()
  const { data, error, reload } = useData<Option[]>(quantity > 0 ? `/items/${itemId}/options?quantity=${quantity}${neededBy ? `&neededBy=${neededBy}` : ''}` : null)
  const action = useAction()
  if (!data) return <Loading error={error} />
  const u = unit(items.get(itemId)!.stockUnit)
  return (
    <>
      {action.problem}
      <Table head={[t('supplier'), '#' + t('option.order'), '#' + t('price'), '#' + t('cost.freight'), '#' + t('cost.duty'), '#' + t('cost.fees'), '#' + t('option.landed'), t('option.arrival'), '']}>
        {data.map(o => (
          <tr key={`${o.supplierPartId}-${o.routeId}`}>
            <td><b>{o.supplierName}</b><small>{o.supplierCode} · {dynamic('mode.' + o.mode)} · {o.terms}</small></td>
            <td className="n">{num(o.orderQuantity)} {u}</td>
            {o.landed ? <>
              <td className="n">{num(o.landed.unitPrice, 4)} {o.landed.currency}</td><td className="n">{money(o.landed.cost.freight)}</td><td className="n">{money(o.landed.cost.duty)}</td><td className="n">{money(o.landed.cost.fees)}</td>
              <td className="n"><b>{num(o.unitCostTry!)} TRY</b>{o.terms !== 'DAP' && <small>{t('option.vat')}: {money(o.landed.importVat)}</small>}</td></> : <td colSpan={5} className="problem">{o.problem}</td>}
            <td>{date(o.arrivalIfOrderedToday)}<small>{o.totalDays} {t('days')}</small>{!o.onTime && <small className="late">{t('option.late')}</small>}</td>
            <td>{o.inPlan ? <span className="tag good">{t('option.inPlan')}</span> : can('EditProducts') &&
              <button disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `/supplier-parts/${o.supplierPartId}/prefer`, { routeId: o.routeId }); reload(); onUsed() })}>{t('option.use')}</button>}</td>
          </tr>
        ))}
      </Table>
    </>
  )
}

function Compare({ purchase, onClose, onDone }: { purchase: PlannedPurchase; onClose: () => void; onDone: () => void }) {
  const { t, items, named } = useApp()
  return <Dialog wide title={`${t('supply.compare')}: ${named(items.get(purchase.itemId))}`} onClose={onClose}><Options itemId={purchase.itemId} quantity={purchase.quantity} neededBy={purchase.available} onUsed={onDone} /></Dialog>
}

function MoveShipment({ shipment, onClose, onDone }: { shipment: Shipment; onClose: () => void; onDone: () => void }) {
  const { t, meta, can } = useApp()
  const [newEta, setNewEta] = useState(shipment.eta)
  const [reason, setReason] = useState('')
  const [extraCostTry, setExtra] = useState(0)
  const [impact, setImpact] = useState<Impact>()
  const action = useAction()
  return (
    <Dialog wide title={`${t('supply.changeEta')}: ${shipment.reference}`} onClose={onClose}>
      <Form submit={t('supply.preview')} onSubmit={async () => setImpact(await call<Impact>('POST', '/plan/simulate', { shipmentId: shipment.id, newEta, extraCostTry, exchangeRateChangePct: 0 }))}>
        <Field label={t('supply.newEta')}><input type="date" required min={meta.today} value={newEta} onChange={e => { setNewEta(e.target.value); setImpact(undefined) }} /></Field>
        <Field label={t('supply.extraCost')}><NumberInput value={extraCostTry} onChange={n => { setExtra(n); setImpact(undefined) }} /></Field>
        {can('UpdateShipments') && <Field label={t('supply.reason')}><input value={reason} onChange={e => setReason(e.target.value)} /></Field>}
      </Form>
      {impact && <ImpactView impact={impact} />}
      {action.problem}
      {impact && can('UpdateShipments') && <div className="actions"><button className="primary" disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `/shipments/${shipment.id}/eta`, { newEta, reason, extraCostTry }); onDone() })}>{t('supply.saveEta')}</button></div>}
    </Dialog>
  )
}

export function ImpactView({ impact }: { impact: Impact }) {
  const { t, date, money, can } = useApp()
  const costs = can('ViewCosts')
  if (!impact.orders.length && !impact.jobs.length) return <p>{t('impact.none')}</p>
  return (
    <>
      <h3>{t('impact.orders')}</h3>
      <Table head={[t('order'), t('impact.delivery'), t('status'), ...(costs ? ['#' + t('orders.margin') + ' (TRY)'] : [])]}>
        {impact.orders.map(({ before: b, after: a }) => (
          <tr key={a.number}><td><b>{a.number}</b><small>{a.customer}</small></td><td>{date(b.expectedDate)} → <b>{date(a.expectedDate)}</b></td>
            <td>{a.daysLate > 0 ? <span className="tag bad">{t('orders.late', { n: a.daysLate })}</span> : <span className="tag good">{t('orders.onTime')}</span>}</td>
            {costs && <td className="n">{b.marginTry !== null && a.marginTry !== null && <>{money(b.marginTry)} → <b>{money(a.marginTry)}</b></>}</td>}</tr>
        ))}
      </Table>
      {costs && impact.marginBefore !== null && impact.marginAfter !== null && <p>{t('impact.marginChange')}: <b>{money(impact.marginAfter - impact.marginBefore)} TRY</b></p>}
      <h3>{t('impact.jobs')}</h3>
      <Table head={[t('product'), t('order'), t('start'), t('finish')]}>
        {impact.jobs.map(j => <tr key={j.itemCode + j.orderNumber}><td>{j.itemCode}</td><td>{j.orderNumber}</td><td>{date(j.oldStart)} → <b>{date(j.newStart)}</b></td><td>{date(j.oldFinish)} → <b>{date(j.newFinish)}</b></td></tr>)}
      </Table>
    </>
  )
}

export function Receive({ shipment, itemId, onClose, onDone }: { shipment: Shipment; itemId: number; onClose: () => void; onDone: () => void }) {
  const { t, items, lang } = useApp()
  const item = items.get(itemId)!
  const places = usePlaces()
  const [placeId, setPlace] = useState(item.homePlaceId)
  const [supplierLot, setSupplierLot] = useState('')
  const [received, setReceived] = useState(false)
  const open = shipment.quantity - shipment.receivedQuantity
  const [quantity, setQuantity] = useState(open)
  // Numbers were just given, so the labels are printed now.
  if (received) return (
    <Dialog title={`${t('supply.receive')}: ${shipment.reference}`} onClose={onDone}><p>{t('labels.ready')}</p>
      <div className="actions"><a href={`/api/labels.pdf?source=${encodeURIComponent(shipment.reference)}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a><button className="primary" onClick={onDone}>{t('close')}</button></div></Dialog>
  )
  return (
    <Dialog title={`${t('supply.receive')}: ${shipment.reference}`} onClose={onClose}>
      <Form submit={t('supply.receive')} onSubmit={async () => { await call('POST', `/shipments/${shipment.id}/receive`, { quantity, supplierLot, placeId }); if (item.tracking === 'None') onDone(); else setReceived(true) }}>
        <Field label={t('quantity')}><NumberInput value={quantity} max={open} onChange={setQuantity} /></Field>
        {item.tracking !== 'None' && <Field label={t('lots.supplierNumber')} hint={t('lots.supplierHint')}><input value={supplierLot} onChange={e => setSupplierLot(e.target.value)} /></Field>}
        {!item.inspect && <Field label={t('places.putOn')}><select value={placeId ?? ''} onChange={e => setPlace(Number(e.target.value) || null)}>{places.options(t('places.usual')).map(([id, label]) => <option key={id ?? 0} value={id ?? ''}>{label}</option>)}</select></Field>}
        {item.inspect && <p className="full muted">{t('quality.willHold')}</p>}
      </Form>
    </Dialog>
  )
}

