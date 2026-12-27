import { useState } from 'react'
import { call, useData } from '../api'
import { languages, useApp } from '../app'
import type { Charge, DocumentStatus, EDocuments, Order } from '../types'
import { addDays, Confirm, Dialog, Fields, Form, Loading, Table, useAction, type FieldSpec } from '../ui'
import { ChargeTable } from './Orders'

type Waiting = NonNullable<EDocuments['toInvoice']>[0]
const colours: Record<DocumentStatus, string> = { Ready: 'warn', Sending: 'warn', Sent: 'good', Accepted: 'good', Rejected: 'bad', Failed: 'bad', Cancelled: 'bad' }

export function DocumentsPage() {
  const { t, date, price, num, can, dynamic, lang } = useApp()
  const { data, error, reload } = useData<EDocuments>('/edocuments')
  const orders = useData<Order[]>('/orders')
  const [invoicing, setInvoicing] = useState<Waiting>()
  const [charging, setCharging] = useState<Waiting>()
  const [cancelling, setCancelling] = useState<{ path: string; number: string }>()
  const action = useAction()
  if (!data || !orders.data) return <Loading error={error ?? orders.error} />
  const done = () => { setInvoicing(undefined); setCharging(undefined); setCancelling(undefined); reload(); orders.reload() }
  const chargesOf = (w: Waiting) => orders.data!.find(o => o.id === w.orderId)?.cancellations.find(c => c.id === w.cancellationId)?.charges ?? []
  const time = (at: string) => new Date(at).toLocaleString(languages[lang].locale, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Europe/Istanbul' })
  const local = (at: string) => new Date(at).toLocaleString(languages[lang].locale, { dateStyle: 'medium', timeStyle: 'short' })
  const files = (path: string) => <span className="files"><a href={`/api${path}/document.pdf?lang=${lang}`}>PDF</a><a href={`/api${path}/document.docx?lang=${lang}`}>Word</a><a href={`/api${path}/xml`}>XML</a></span>
  const buttons = (path: string, d: { number: string; status: DocumentStatus }) => <>
    {data.connected && (d.status === 'Ready' || d.status === 'Failed') && <button disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `${path}/send`); reload() })}>{t('doc.send')}</button>}
    {data.connected && (d.status === 'Sending' || d.status === 'Sent') && <button disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `${path}/refresh`); reload() })}>{t('doc.refresh')}</button>}
    {d.status === 'Ready' && <button onClick={() => setCancelling({ path, number: d.number })}>{t('doc.cancel')}</button>}</>
  const status = (d: { status: DocumentStatus; statusNote: string }) => <><span className={`tag ${colours[d.status]}`}>{dynamic('doc.' + d.status)}</span>{d.statusNote && <small>{d.statusNote}</small>}</>
  return (
    <>
      <div className="title"><h1>{t('nav.documents')}</h1></div>
      {!data.connected && <section className="answer warn first"><h2>{t('doc.notConnected')}</h2><p>{t('doc.notConnectedHint')}</p></section>}
      {action.problem}
      {data.toInvoice && <><h2>{t('doc.toInvoice')}</h2>
        <Table head={[t('order'), t('doc.for'), t('date'), t('doc.lastDay'), '#' + t('doc.net'), '']}>
          {data.toInvoice.map(w => <tr key={`${w.orderId}-${w.cancellationId}-${w.despatchId}`}><td><b>{w.number}</b><small>{w.customer}</small></td><td>{t(w.cancellationId ? 'doc.cancellationCharge' : 'doc.delivery')}<small>{w.despatch}</small></td><td>{date(w.date)}</td>
            <td className={w.late ? 'late' : ''}>{date(w.lastDay)}</td><td className="n">{price(w.net)} {w.currency}</td>
            <td className="n buttons">{can('CreateInvoices') && <>{w.cancellationId && <button onClick={() => setCharging(w)}>{t('doc.review')}</button>}<button className="primary" onClick={() => setInvoicing(w)}>{t('doc.createInvoice')}</button></>}</td></tr>)}
        </Table></>}
      {data.invoices && <><h2>{t('doc.invoices')}</h2>
        <Table head={[t('doc.invoice'), t('order'), '#' + t('doc.net'), '#' + t('vat'), '#' + t('total'), t('doc.due'), t('status'), '']}>
          {data.invoices.map(i => <tr key={i.id}><td><b>{i.number}</b><small>{dynamic('doc.kind.' + i.kind)} · {time(i.issuedAt)}</small></td><td>{i.order}{i.forCancellation && <small>{t('doc.cancellationCharge')}</small>}<small>{i.customer}</small></td>
            <td className="n">{price(i.net)}</td><td className="n">{price(i.vat)}</td><td className="n"><b>{price(i.total)} {i.currency}</b></td><td>{i.dueDate ? date(i.dueDate) : ''}</td><td>{status(i)}</td>
            <td className="n buttons">{can('CreateInvoices') && <>{files(`/invoices/${i.id}`)}{buttons(`/invoices/${i.id}`, i)}</>}</td></tr>)}
        </Table></>}
      <h2>{t('doc.despatches')}</h2>
      <Table head={[t('doc.despatch'), t('order'), '#' + t('quantity'), t('doc.leaves'), t('ship.plate'), t('status'), '']}>
        {data.despatches.map(d => <tr key={d.id}><td><b>{d.number}</b><small>{time(d.issuedAt)}</small></td><td>{d.order}<small>{d.customer}</small></td><td className="n">{num(d.quantity)}{d.quantity !== d.orderQuantity && <small>/ {num(d.orderQuantity)}</small>}</td><td>{local(d.leavesAt)}</td><td>{d.plate}<small>{d.carrierName}</small></td><td>{status(d)}</td>
          <td className="n buttons">{can('DeliverOrders') && <>{files(`/despatches/${d.id}`)}{buttons(`/despatches/${d.id}`, d)}</>}</td></tr>)}
      </Table>
      {invoicing && <InvoiceForm waiting={invoicing} charges={chargesOf(invoicing)} onClose={() => setInvoicing(undefined)} onDone={done} />}
      {charging && <Charges waiting={charging} start={chargesOf(charging)} onClose={() => setCharging(undefined)} onDone={done} />}
      {cancelling && <Confirm title={`${t('doc.cancel')}: ${cancelling.number}`} text={t(cancelling.path.startsWith('/despatches') ? 'doc.cancelDespatchHint' : 'doc.cancelInvoiceHint')} submit={t('doc.cancel')} run={() => call('POST', `${cancelling.path}/cancel`)} onClose={() => setCancelling(undefined)} onDone={done} />}
    </>
  )
}

function InvoiceForm({ waiting: w, charges, onClose, onDone }: { waiting: Waiting; charges: Charge[]; onClose: () => void; onDone: () => void }) {
  const { data, error } = useData<{ exchange: { currency: string; rateToTry: number; validFrom: string; validTo: string | null }[] }>(w.currency === 'TRY' ? null : '/rates')
  const { t, meta, num, price } = useApp()
  const known = data?.exchange.find(r => r.currency === w.currency && r.validFrom <= meta.today && (!r.validTo || r.validTo > meta.today))?.rateToTry
  if (w.currency !== 'TRY' && !data) return <Dialog title={t('doc.createInvoice')} onClose={onClose}><Loading error={error} /></Dialog>
  return (
    <Dialog title={`${t('doc.createInvoice')}: ${w.number}`} onClose={onClose}>
      <p>{w.customer}: <b>{price(w.net)} {w.currency}</b> + {t('vat')}</p>
      {charges.length > 0 && <Table head={[t('name'), '#' + t('quantity'), '#' + t('price'), '#' + t('vatPct')]}>{charges.map((c, i) => <tr key={i}><td>{c.name}</td><td className="n">{num(c.quantity)}</td><td className="n">{price(c.unitPrice)}</td><td className="n">{num(c.vatPct)}</td></tr>)}</Table>}
      <p className="muted">{t('doc.checkHint')}</p>
      <InvoiceFields w={w} rate={known ?? 0} onDone={onDone} />
    </Dialog>
  )
}

function InvoiceFields({ w, rate, onDone }: { w: Waiting; rate: number; onDone: () => void }) {
  const { t, meta, dynamic } = useApp()
  const [v, set] = useState({ exchangeRate: w.currency === 'TRY' ? 1 : rate, dueDate: addDays(meta.today, w.paymentDays) as string | null, mode: 'Road', note: '' })
  const fields: FieldSpec<typeof v>[] = [
    { key: 'dueDate', label: t('doc.due'), type: 'date', optional: true, from: meta.today },
    { key: 'exchangeRate', label: t('doc.rate', { c: w.currency }), type: 'number', hint: t('doc.rateHint'), when: () => w.currency !== 'TRY' },
    { key: 'mode', label: t('items.route'), options: ['Road', 'Sea', 'Air'].map(m => [m, dynamic('mode.' + m)]), when: () => w.countryCode !== 'TR' && !w.cancellationId },
    { key: 'note', label: t('quotes.note'), optional: true },
  ]
  return <Form submit={t('doc.createInvoice')} onSubmit={async () => { await call('POST', w.cancellationId ? `/cancellations/${w.cancellationId}/invoice` : w.despatchId ? `/orders/${w.orderId}/despatches/${w.despatchId}/invoice` : `/orders/${w.orderId}/invoice`, v); onDone() }}><Fields value={v} set={set} fields={fields} /></Form>
}

function Charges({ waiting: w, start, onClose, onDone }: { waiting: Waiting; start: Charge[]; onClose: () => void; onDone: () => void }) {
  const { t } = useApp()
  const [charges, set] = useState(start)
  return <Dialog wide title={`${t('doc.review')}: ${w.number}, ${w.customer}`} onClose={onClose}>
    <Form submit={t('save')} onSubmit={async () => { await call('PUT', `/cancellations/${w.cancellationId}/charges`, charges); onDone() }}><div className="full"><ChargeTable charges={charges} set={set} currency={w.currency} /></div></Form></Dialog>
}
