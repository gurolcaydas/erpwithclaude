import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { allTerms, type OrderPlan, type PlanResponse, type Terms } from '../types'
import { CostLines, Dialog, Field, Form, ItemName, Loading, NumberInput, Table, useAction } from '../ui'

export function Cause({ order }: { order: OrderPlan }) {
  const { dynamic } = useApp()
  if (!order.cause) return null
  return <small className="cause">{dynamic('cause.' + order.cause.reason)}: {order.cause.reference}<br />{order.cause.path.join(' › ')}</small>
}

export function OrdersPage() {
  const { t, date, money, num, can, reloadItems } = useApp()
  const { data, error, reload } = useData<PlanResponse>('/plan')
  const all = useData<{ id: number; number: string; customer: string; itemId: number; quantity: number; deliveredOn: string | null }[]>('/orders')
  const [creating, setCreating] = useState(false)
  const [shown, setShown] = useState<OrderPlan>()
  const action = useAction()
  if (!data) return <Loading error={error} />
  const costs = can('ViewCosts')
  const delivered = all.data?.filter(o => o.deliveredOn) ?? []
  const refresh = () => { reload(); all.reload(); reloadItems() }
  return (
    <>
      <div className="title"><h1>{t('orders.title')}</h1>{can('CreateOrders') && <button className="primary" onClick={() => setCreating(true)}>{t('orders.new')}</button>}</div>
      {action.problem}
      <Table head={[t('order'), t('product'), '#' + t('quantity'), t('orders.promised'), t('orders.expected'), t('status'), ...(costs ? ['#' + t('orders.margin') + ' (TRY)'] : []), '']}>
        {data.plan.orders.map(o => (
          <tr key={o.orderId}>
            <td><b>{o.number}</b><small>{o.customer}</small></td>
            <td><ItemName id={o.itemId} /></td>
            <td className="n">{num(o.quantity)}</td>
            <td>{date(o.promisedDate)}</td>
            <td>{date(o.expectedDate)}</td>
            <td>{o.daysLate > 0 ? <span className="tag bad">{t('orders.late', { n: o.daysLate })}</span> : <span className="tag good">{t('orders.onTime')}</span>}<Cause order={o} /></td>
            {costs && <td className="n">{o.marginTry === null ? <small className="problem">{o.costProblem}</small> : <button className="link" onClick={() => setShown(o)}>{money(o.marginTry)}<small>%{num(o.marginPct ?? 0, 1)}</small></button>}</td>}
            <td className="n">{can('DeliverOrders') && <button disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `/orders/${o.orderId}/deliver`); refresh() })}>{t('orders.deliver')}</button>}</td>
          </tr>
        ))}
      </Table>
      {delivered.length > 0 && <><h2>{t('orders.delivered')}</h2>
        <Table head={[t('order'), t('product'), '#' + t('quantity'), t('date')]}>
          {delivered.map(o => <tr key={o.id}><td><b>{o.number}</b><small>{o.customer}</small></td><td><ItemName id={o.itemId} /></td><td className="n">{num(o.quantity)}</td><td>{date(o.deliveredOn!)}</td></tr>)}
        </Table></>}
      {creating && <NewOrder onClose={() => setCreating(false)} onDone={() => { setCreating(false); refresh() }} />}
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

function NewOrder({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const { t, meta, items, named } = useApp()
  const [o, set] = useState({
    customer: '', country: 'Türkiye', itemId: 0, quantity: 10, unitPrice: 0, currency: 'TRY', requestedDate: '', deliveryDays: 2, terms: 'EXW' as Terms,
    originCharges: 0, freight: 0, insurance: 0, importDutyPct: 0, importFees: 0,
  })
  const number = (key: 'quantity' | 'unitPrice' | 'deliveryDays' | 'originCharges' | 'freight' | 'insurance' | 'importDutyPct' | 'importFees', label: string, step: number | 'any' = 'any') =>
    <Field label={label}><NumberInput value={o[key]} step={step} onChange={n => set({ ...o, [key]: n })} /></Field>
  return (
    <Dialog title={t('orders.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', '/orders', o); onDone() }}>
        <Field label={t('customer')}><input required value={o.customer} onChange={e => set({ ...o, customer: e.target.value })} /></Field>
        <Field label={t('country')}><input required value={o.country} onChange={e => set({ ...o, country: e.target.value })} /></Field>
        <Field label={t('product')}><select required value={o.itemId || ''} onChange={e => set({ ...o, itemId: Number(e.target.value) })}>
          <option value="" />{[...items.values()].filter(i => i.type === 'Make').map(i => <option key={i.id} value={i.id}>{i.code} · {named(i)}</option>)}</select></Field>
        {number('quantity', t('quantity'))}
        {number('unitPrice', t('orders.unitPrice'))}
        <Field label={t('currency')}><select value={o.currency} onChange={e => set({ ...o, currency: e.target.value })}>{['TRY', ...meta.currencies].map(c => <option key={c}>{c}</option>)}</select></Field>
        <Field label={t('orders.requestedDate')}><input type="date" required min={meta.today} value={o.requestedDate} onChange={e => set({ ...o, requestedDate: e.target.value })} /></Field>
        {number('deliveryDays', t('orders.deliveryDays'), 1)}
        <Field label={t('orders.terms')}><select value={o.terms} onChange={e => set({ ...o, terms: e.target.value as Terms })}>{allTerms.map(x => <option key={x}>{x}</option>)}</select></Field>
        <fieldset><legend>{t('orders.exportCosts')}</legend><p className="muted">{t('orders.exportHint')}</p>
          <div className="fields">
            {number('originCharges', t('sell.origin'))}{number('freight', t('sell.freight'))}{number('insurance', t('sell.insurance'))}
            {number('importDutyPct', t('sell.importDutyPct'))}{number('importFees', t('sell.importFees'))}
          </div></fieldset>
      </Form>
    </Dialog>
  )
}
