import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { Offer, PurchaseRequest, RequestState, RequestStatus } from '../types'
import { addDays, Confirm, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, RecordForm, Table, useAction, useHash } from '../ui'

const tag: Record<RequestStatus, string> = { Open: '', Waiting: 'warn', Approved: 'good', Ordered: 'good', Cancelled: '' }

export function RequestsPage() {
  const { t, num, date, money, can, dynamic, items, named } = useApp()
  const [, id] = useHash()
  const { data, error, reload } = useData<RequestState>('/purchase-requests')
  const [creating, setCreating] = useState(false)
  if (!data) return <Loading error={error} />
  const one = data.requests.find(r => r.id === Number(id))
  if (one) return <Request key={one.id} request={one} state={data} reload={reload} />
  const waiting = data.requests.filter(r => r.canDecide)
  const open = data.requests.filter(r => !waiting.includes(r) && !['Ordered', 'Cancelled'].includes(r.status))
  const closed = data.requests.filter(r => ['Ordered', 'Cancelled'].includes(r.status))
  const list = (rows: PurchaseRequest[]) => (
    <Table head={[t('requests.request'), t('requests.items'), t('status'), '#' + t('requests.offers'), '#' + t('requests.best'), t('requests.neededBy'), '']}>
      {rows.map(r => {
        const offers = r.offers.filter(o => o.cost).map(o => o.cost!.landedTry)
        return <tr key={r.id}><td><b>{r.number}</b><small>{date(r.createdOn)} · {r.createdBy}</small></td><td>{r.lines.slice(0, 3).map(l => <span key={l.itemId} className="row">{num(l.quantity)} × {named(items.get(l.itemId))}</span>)}{r.lines.length > 3 && <small>+{r.lines.length - 3}</small>}<small>{r.reason}</small></td>
          <td><span className={`tag ${tag[r.status]}`}>{dynamic('requests.status.' + r.status)}</span>{r.purchaseOrder && <small>{r.purchaseOrder}</small>}</td><td className="n">{r.offers.length}</td><td className="n">{offers.length > 0 ? money(Math.min(...offers)) : '–'}</td><td>{r.neededBy && date(r.neededBy)}</td>
          <td className="n"><a href={`#/requests/${r.id}`}>{t(r.canDecide ? 'requests.decide' : 'requests.see')}</a></td></tr>
      })}
    </Table>
  )
  return (
    <>
      <div className="title"><h1>{t('nav.requests')}</h1>{can('RequestPurchases') && <button className="primary" onClick={() => setCreating(true)}>{t('requests.new')}</button>}</div>
      <p className="muted">{t('requests.hint')} {data.approvalFromTry !== null && t('requests.from', { n: money(data.approvalFromTry) })} {data.limit !== null && data.limit > 0 && t('requests.yourLimit', { n: money(data.limit) })}</p>
      {waiting.length > 0 && <><h2>{t('requests.waitingForYou')}</h2>{list(waiting)}</>}
      <h2>{t('requests.open')}</h2>{list(open)}
      <h2>{t('requests.closed')}</h2>{list(closed)}
      {creating && <RequestForm onClose={() => setCreating(false)} onDone={() => { setCreating(false); reload() }} />}
    </>
  )
}

function RequestForm({ request, onClose, onDone }: { request?: PurchaseRequest; onClose: () => void; onDone: () => void }) {
  const { t, items, named, unit } = useApp()
  const [v, set] = useState({ neededBy: request?.neededBy ?? null as string | null, reason: request?.reason ?? '' })
  const [lines, setLines] = useState<PurchaseRequest['lines']>(request?.lines ?? [{ itemId: 0, quantity: 1, for: [] }])
  const change = (i: number, x: Partial<PurchaseRequest['lines'][0]>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...x } : l)))
  const bought = [...items.values()].filter(i => i.active && i.type === 'Buy')
  return (
    <Dialog title={request?.number ?? t('requests.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { const body = { ...v, lines }; await (request ? call('PUT', `/purchase-requests/${request.id}`, body) : call('POST', '/purchase-requests', body)); onDone() }}>
        <Fields value={v} set={set} fields={[{ key: 'neededBy', label: t('requests.neededBy'), type: 'date', optional: true }, { key: 'reason', label: t('requests.why'), optional: true }]} />
        <div className="full">{lines.map((l, i) => (
          <div key={i} className="inline spaced">
            <Field label={t('items.part')}><select required value={l.itemId || ''} onChange={e => change(i, { itemId: Number(e.target.value), for: [] })}><option value="" />{bought.filter(x => x.id === l.itemId || !lines.some(o => o.itemId === x.id)).map(x => <option key={x.id} value={x.id}>{x.code} · {named(x)}</option>)}</select></Field>
            <Field label={`${t('quantity')} (${unit(items.get(l.itemId)?.stockUnit ?? 'adet')})`}><NumberInput value={l.quantity} onChange={quantity => change(i, { quantity })} step={items.get(l.itemId)?.wholeUnits ? 1 : 'any'} /></Field>
            {lines.length > 1 && <button type="button" onClick={() => setLines(lines.filter((_, k) => k !== i))}>{t('remove')}</button>}
          </div>))}
          <button type="button" className="spaced" onClick={() => setLines([...lines, { itemId: 0, quantity: 1, for: [] }])}>{t('items.addPart')}</button></div>
      </Form>
    </Dialog>
  )
}

function Request({ request: r, state, reload }: { request: PurchaseRequest; state: RequestState; reload: () => void }) {
  const { t, num, date, money, price, can, dynamic, items, unit, meta, lang } = useApp()
  const action = useAction()
  const [editing, setEditing] = useState(false)
  const [offer, setOffer] = useState<Offer | 'new'>()
  const [asking, setAsking] = useState<{ kind: 'submit'; offer: Offer } | { kind: 'approve' | 'reject' | 'cancel' | 'order' }>()
  const buyer = can('CreatePurchases')
  const requester = can('RequestPurchases') || buyer
  const open = r.status === 'Open'
  const post = (path: string, body?: unknown) => call('POST', `/purchase-requests/${r.id}/${path}`, body)
  const done = () => { setEditing(false); setOffer(undefined); setAsking(undefined); reload() }
  const close = () => { setEditing(false); setOffer(undefined); setAsking(undefined) }
  const priced = r.offers.filter(o => o.cost && !o.expired)
  const cheapest = Math.min(...priced.map(o => o.cost!.landedTry))
  const fastest = priced.map(o => o.cost!.arrival).sort()[0]
  const chosen = r.offers.find(o => o.id === r.offerId)
  const file = (supplierId: number, format: string) => `/api/purchase-requests/${r.id}/document.${format}?supplierId=${supplierId}&lang=${lang}`
  const sellers = meta.suppliers.filter(s => s.active)
  const [supplier, setSupplier] = useState(0)
  return (
    <>
      <p><a href="#/requests">{t('requests.all')}</a></p>
      <div className="title"><h1>{r.number}</h1><span className="buttons">
        {open && requester && r.offers.length === 0 && <button onClick={() => setEditing(true)}>{t('edit')}</button>}
        {['Open', 'Waiting', 'Approved'].includes(r.status) && requester && <button onClick={() => setAsking({ kind: 'cancel' })}>{t('requests.cancel')}</button>}
        {['Waiting', 'Approved'].includes(r.status) && requester && <button disabled={action.busy} onClick={() => action.run(async () => { await post('reopen'); reload() })}>{t('requests.reopen')}</button>}
        {r.canDecide && <><button onClick={() => setAsking({ kind: 'reject' })}>{t('requests.reject')}</button><button className="primary" onClick={() => setAsking({ kind: 'approve' })}>{t('requests.approve')}</button></>}
        {r.status === 'Approved' && buyer && <button className="primary" onClick={() => setAsking({ kind: 'order' })}>{t('requests.order')}</button>}</span></div>
      {action.problem}
      <dl><div><dt>{t('status')}</dt><dd><span className={`tag ${tag[r.status]}`}>{dynamic('requests.status.' + r.status)}</span></dd></div>{r.neededBy && <div><dt>{t('requests.neededBy')}</dt><dd>{date(r.neededBy)}</dd></div>}<div><dt>{t('requests.by')}</dt><dd>{r.createdBy}, {date(r.createdOn)}</dd></div>{r.reason && <div><dt>{t('requests.why')}</dt><dd>{r.reason}</dd></div>}{r.purchaseOrder && <div><dt>{t('requests.purchase')}</dt><dd><a href="#/supply">{r.purchaseOrder}</a></dd></div>}</dl>
      {r.status === 'Waiting' && !r.canDecide && <p className="answer warn first">{t('requests.waits')}</p>}
      <Table head={[t('items.part'), '#' + t('quantity'), t('for')]}>
        {r.lines.map(l => <tr key={l.itemId}><td><ItemName id={l.itemId} /></td><td className="n">{num(l.quantity)} {unit(items.get(l.itemId)?.stockUnit ?? '')}</td><td>{[...new Set(l.for.map(p => (p.orderNumber === 'FORECAST' ? t('forecast.tag') : p.orderNumber ?? t('stock'))))].join(', ') || '–'}</td></tr>)}
      </Table>
      {open && buyer && <><h2>{t('requests.ask')}</h2><p className="muted">{t('requests.askHint')}</p><div className="inline"><Field label={t('supplier')}><select value={supplier || ''} onChange={e => setSupplier(Number(e.target.value))}><option value="" />{sellers.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
        {supplier > 0 && <span className="files"><a href={file(supplier, 'pdf')} target="_blank" rel="noreferrer">PDF</a><a href={file(supplier, 'docx')}>Word</a></span>}</div></>}
      <div className="title"><h2>{t('requests.offers')}</h2>{open && buyer && <button className="primary" onClick={() => setOffer('new')}>{t('requests.addOffer')}</button>}</div>
      {r.offers.length === 0 && <p className="muted">{t('requests.noOffers')}</p>}
      <div className="offers">
        {r.offers.map(o => (
          <section key={o.id} className={o.id === r.offerId ? 'chosen' : ''}>
            <h3>{o.supplierName}<small>{dynamic('mode.' + o.mode)} {o.terms}</small></h3>
            {o.cost && o.cost.landedTry === cheapest && <span className="tag good">{t('requests.cheapest')}</span>} {o.cost && o.cost.arrival === fastest && <span className="tag good">{t('requests.fastest')}</span>} {o.id === r.offerId && <span className="tag">{t('requests.chosen')}</span>} {o.expired && <span className="tag bad">{t('requests.expired')}</span>}
            <table className="lines"><tbody>
              {o.total !== null && <tr><td>{t('requests.price')}</td><td className="n">{price(o.total)} {o.currency}</td></tr>}
              {o.cost && <><tr><td>{t('requests.landed')}</td><td className="n"><b>{money(o.cost.landedTry)} TRY</b></td></tr><tr><td>{t('requests.arrival')}</td><td className={`n ${r.neededBy && o.cost.arrival > r.neededBy ? 'late' : ''}`}>{date(o.cost.arrival)}</td></tr></>}
              <tr><td>{t('items.lead')}</td><td className="n">{o.leadTimeDays}</td></tr>{o.validUntil && <tr><td>{t('requests.validUntil')}</td><td className="n">{date(o.validUntil)}</td></tr>}
            </tbody></table>
            {o.lines.map(l => l.unitPrice !== null && <small key={l.itemId} className="row"><span>{num(l.quantity)} × {items.get(l.itemId)?.code}</span><span>{price(l.unitPrice)}</span></small>)}
            {o.cost && o.cost.unlisted.length > 0 && <p className="muted"><small>{t('requests.unlisted', { n: o.cost.unlisted.map(i => items.get(i)?.code).join(', ') })}</small></p>}
            {o.note && <p>{o.note}</p>}
            {open && buyer && <div className="buttons spaced"><button onClick={() => setOffer(o)}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/purchase-requests/${r.id}/offers/${o.id}`); reload() })}>{t('delete')}</button>{!o.expired && <button className="primary" onClick={() => setAsking({ kind: 'submit', offer: o })}>{t('requests.choose')}</button>}</div>}
          </section>))}
      </div>
      {r.decisions.length > 0 && <><h2>{t('requests.history')}</h2><Table head={[t('date'), t('status'), t('requests.by'), '#' + t('requests.amount'), t('money.note')]}>
        {r.decisions.map((d, i) => <tr key={i}><td>{new Date(d.at).toLocaleString(lang, { dateStyle: 'medium', timeStyle: 'short' })}</td><td>{dynamic('requests.did.' + d.kind)}</td><td>{d.by}</td><td className="n">{d.amountTry !== null && money(d.amountTry)}</td><td>{d.note}</td></tr>)}</Table></>}
      {editing && <RequestForm request={r} onClose={close} onDone={done} />}
      {offer && <OfferForm request={r} offer={offer === 'new' ? undefined : offer} onClose={close} onDone={done} />}
      {asking?.kind === 'submit' && <RecordForm title={t('requests.choose')} submit={t('requests.choose')} start={{ note: '' }} fields={[{ key: 'note', label: t('requests.whyThis'), type: 'long', optional: true }]} save={v => post('submit', { offerId: asking.offer.id, ...v })} onClose={close} onDone={done}>
        <p>{asking.offer.supplierName}{asking.offer.cost && `: ${money(asking.offer.cost.goodsTry)} TRY`}. {asking.offer.cost && state.approvalFromTry !== null && t(state.limit === null || asking.offer.cost.goodsTry < state.approvalFromTry || asking.offer.cost.goodsTry <= state.limit ? 'requests.inLimit' : 'requests.overLimit')}</p></RecordForm>}
      {(asking?.kind === 'approve' || asking?.kind === 'reject') && <RecordForm title={t(asking.kind === 'approve' ? 'requests.approve' : 'requests.reject')} submit={t(asking.kind === 'approve' ? 'requests.approve' : 'requests.reject')} start={{ note: '' }} fields={[{ key: 'note', label: t('money.note'), type: 'long', optional: asking.kind === 'approve' }]} save={v => post(asking.kind, v)} onClose={close} onDone={done}>
        {chosen && <p>{chosen.supplierName}{chosen.cost && `: ${money(chosen.cost.goodsTry)} TRY`}</p>}</RecordForm>}
      {asking?.kind === 'order' && <Confirm title={t('requests.order')} text={t('requests.orderText', { n: chosen?.supplierName ?? '' })} submit={t('requests.order')} run={() => post('order')} onClose={close} onDone={done} />}
      {asking?.kind === 'cancel' && <Confirm title={t('requests.cancel')} text={t('requests.cancelText')} submit={t('requests.cancel')} run={() => post('cancel')} onClose={close} onDone={done} />}
    </>
  )
}

function OfferForm({ request, offer, onClose, onDone }: { request: PurchaseRequest; offer?: Offer; onClose: () => void; onDone: () => void }) {
  const { t, meta, items, named, num, dynamic } = useApp()
  const first = offer ? { supplierId: offer.supplierId, routeId: offer.routeId } : { supplierId: 0, routeId: 0 }
  const [v, set] = useState({ ...first, currency: offer?.currency ?? 'TRY', leadTimeDays: offer?.leadTimeDays ?? 14, validUntil: offer ? offer.validUntil : addDays(meta.today, 30), note: offer?.note ?? '' })
  const [lines, setLines] = useState(request.lines.map(l => offer?.lines.find(o => o.itemId === l.itemId) ?? { itemId: l.itemId, quantity: l.quantity, unitPrice: 0 }))
  const action = useAction()
  const suppliers = meta.suppliers.filter(s => s.routes.length > 0 && (s.active || s.id === v.supplierId))
  const routes = suppliers.find(s => s.id === v.supplierId)?.routes ?? []
  const change = (i: number, x: object) => setLines(lines.map((l, k) => (k === i ? { ...l, ...x } : l)))
  return (
    <Dialog title={offer ? offer.supplierName : t('requests.addOffer')} onClose={onClose}>
      <p className="muted">{t('requests.offerHint')}</p>
      <Form submit={t('save')} onSubmit={async () => { await call(offer ? 'PUT' : 'POST', `/purchase-requests/${request.id}/offers${offer ? `/${offer.id}` : ''}`, { ...v, lines }); onDone() }}
        extra={!offer && <button type="button" disabled={!v.routeId || action.busy} onClick={() => action.run(async () => { await call('POST', `/purchase-requests/${request.id}/offers/from-prices`, { supplierId: v.supplierId, routeId: v.routeId }); onDone() })}>{t('requests.fromPrices')}</button>}>
        <Fields value={v} set={x => { const s = suppliers.find(y => y.id === x.supplierId); set(x.supplierId === v.supplierId ? { ...x, currency: x.routeId === v.routeId ? x.currency : s?.routes.find(r => r.id === x.routeId)?.currency ?? x.currency } : { ...x, routeId: s?.routes[0]?.id ?? 0, currency: s?.routes[0]?.currency ?? x.currency }) }} fields={[
          { key: 'supplierId', label: t('supplier'), options: suppliers.map(s => [s.id, s.name]) }, { key: 'routeId', label: t('items.route'), options: routes.map(r => [r.id, `${dynamic('mode.' + r.mode)} (${r.terms})`]) },
          { key: 'currency', label: t('currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) }, { key: 'leadTimeDays', label: t('items.lead'), type: 'number', step: 1 }, { key: 'validUntil', label: t('requests.validUntil'), type: 'date', optional: true }, { key: 'note', label: t('money.note'), optional: true },
        ]} />
        <div className="full"><Table head={[t('items.part'), '#' + t('requests.asked'), '#' + t('requests.offered'), '#' + t('orders.unitPrice')]}>
          {lines.map((l, i) => { const asked = request.lines.find(x => x.itemId === l.itemId)!.quantity; const item = items.get(l.itemId); return <tr key={l.itemId}><td>{named(item)}<small>{item?.code}</small></td><td className="n">{num(asked)}</td><td className="n"><NumberInput label={`${t('requests.offered')} ${item?.code}`} value={l.quantity} min={asked} onChange={quantity => change(i, { quantity })} /></td><td className="n"><NumberInput label={`${t('orders.unitPrice')} ${item?.code}`} value={l.unitPrice ?? 0} onChange={unitPrice => change(i, { unitPrice })} /></td></tr> })}
        </Table></div>
      </Form>
      {action.problem}
    </Dialog>
  )
}
