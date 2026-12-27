import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { BillBody, MoneyDocument, MoneyState, Payment } from '../types'
import { addDays, Confirm, Dialog, Fields, Form, Loading, NumberInput, RecordForm, Table, useAction, type FieldSpec } from '../ui'

type Party = { customerId: number | null; supplierId: number | null }
const same = (a: Party, b: Party) => a.customerId === b.customerId && a.supplierId === b.supplierId
const cents = (n: number) => Math.round(n * 100) / 100
const tabs = ['customers', 'suppliers', 'payments', 'forecast'] as const

function useParty() {
  const { meta } = useApp()
  return (p: Party) => (p.customerId !== null ? meta.customers.find(c => c.id === p.customerId) : meta.suppliers.find(s => s.id === p.supplierId))
}

export function MoneyPage() {
  const { t } = useApp()
  const { data, error, reload } = useData<MoneyState>('/money')
  const [tab, setTab] = useState<(typeof tabs)[number]>('customers')
  const [bill, setBill] = useState<BillBody & { id?: number }>()
  const [paying, setPaying] = useState<{ party: Party; document?: MoneyDocument }>()
  const [statement, setStatement] = useState<Party>()
  if (!data) return <Loading error={error} />
  const done = () => { setBill(undefined); setPaying(undefined); reload() }
  return (
    <>
      <div className="title"><h1>{t('nav.money')}</h1></div>
      <p className="muted">{t('money.hint')}</p>
      <div className="tabs" role="group" aria-label={t('nav.money')}>{tabs.map(x => <button key={x} aria-pressed={x === tab} onClick={() => setTab(x)}>{t(`money.${x}`)}</button>)}</div>
      {data.missingRates.length > 0 && <p className="problem" role="alert">{t('money.missingRates', { c: data.missingRates.join(', ') })}</p>}
      {tab === 'payments' ? <Payments data={data} reload={reload} /> : tab === 'forecast' ? <Forecast data={data} />
        : <Side key={tab} data={data} customers={tab === 'customers'} onBill={setBill} onPay={(party, document) => setPaying({ party, document })} onStatement={setStatement} reload={reload} />}
      {bill && <BillForm bill={bill} onClose={() => setBill(undefined)} onDone={done} />}
      {paying && <PaymentForm data={data} {...paying} onClose={() => setPaying(undefined)} onDone={done} />}
      {statement && <Statement party={statement} onClose={() => setStatement(undefined)} />}
    </>
  )
}

function Side({ data, customers, onBill, onPay, onStatement, reload }: {
  data: MoneyState; customers: boolean; onBill: (b: BillBody & { id?: number }) => void; onPay: (p: Party, d?: MoneyDocument) => void; onStatement: (p: Party) => void; reload: () => void
}) {
  const { t, price, money, date, meta } = useApp()
  const party = useParty()
  const [closed, setClosed] = useState(false)
  const [cancelling, setCancelling] = useState<MoneyDocument>()
  const sum = customers ? data.customers : data.suppliers
  const mine = (p: Party) => (p.customerId !== null) === customers
  const documents = data.documents.filter(d => mine(d) && (closed || d.open > 0))
  const accounts = data.accounts.filter(mine)
  const empty: BillBody = { number: '', customerId: customers ? 0 : null, supplierId: customers ? null : 0, purchaseOrderId: null, subcontractId: null, date: meta.today, dueDate: addDays(meta.today, 30), currency: 'TRY', net: 0, vat: 0, note: '' }
  return (
    <>
      <dl className="spaced"><div><dt>{t('money.open')}</dt><dd>{money(sum.open)} TRY</dd></div><div><dt>{t('money.overdue')}</dt><dd className={sum.overdue > 0 ? 'late' : ''}>{money(sum.overdue)} TRY</dd></div><div><dt>{t('money.next7')}</dt><dd>{money(sum.next7Days)} TRY</dd></div></dl>

      <div className="title"><h2>{t('money.balances')}</h2><button className="primary" onClick={() => onPay({ customerId: customers ? 0 : null, supplierId: customers ? null : 0 })}>{t('money.newPayment')}</button></div>
      <Table head={[t(customers ? 'customer' : 'supplier'), '#' + t(customers ? 'money.owesUs' : 'money.weOwe'), '#' + t('money.overdue'), '#' + t('money.advance'), '']}>
        {accounts.map(a => <tr key={`${a.customerId}/${a.supplierId}/${a.currency}`}><td><b>{party(a)?.name}</b><small>{party(a)?.code}</small></td>
          <td className="n"><b>{price(a.balance)} {a.currency}</b></td><td className={'n' + (a.overdue > 0 ? ' late' : '')}>{a.overdue > 0 && <>{price(a.overdue)} {a.currency}<small className="late">{t('money.daysLate', { n: a.longestLate })}</small></>}</td>
          <td className="n">{a.advance > 0 && `${price(a.advance)} ${a.currency}`}</td>
          <td className="n buttons"><button onClick={() => onStatement(a)}>{t('money.statement')}</button><button onClick={() => onPay({ customerId: a.customerId, supplierId: a.supplierId })}>{t('money.newPayment')}</button></td></tr>)}
      </Table>

      {!customers && data.toBill.length > 0 && <>
        <h2>{t('money.toBill')}</h2><p className="muted">{t('money.toBillHint')}</p>
        <Table head={[t('money.purchase'), t('supplier'), '#' + t('money.net'), '']}>
          {data.toBill.map(x => <tr key={x.number + x.currency}><td><b>{x.number}</b></td><td>{x.supplier}</td><td className="n">{price(x.net)} {x.currency}</td>
            <td className="n"><button onClick={() => onBill({ ...empty, supplierId: x.supplierId, purchaseOrderId: x.purchaseOrderId, subcontractId: x.subcontractId, currency: x.currency, net: x.net, dueDate: addDays(meta.today, x.paymentDays) })}>{t('money.enterBill')}</button></td></tr>)}
        </Table></>}

      <div className="title"><h2>{t('money.documents')}</h2><span className="inline"><label className="check"><input type="checkbox" checked={closed} onChange={e => setClosed(e.target.checked)} />{t('money.showPaid')}</label>
        <button onClick={() => onBill(empty)}>{t(customers ? 'money.newDebt' : 'money.newBill')}</button></span></div>
      <Table head={[t('money.document'), t(customers ? 'customer' : 'supplier'), t('money.due'), '#' + t('total'), '#' + t('money.left'), t('status'), '']}>
        {documents.map(d => (
          <tr key={d.kind + d.id}><td><b>{d.number}</b><small>{[date(d.date), d.order, d.note].filter(Boolean).join(' · ')}</small></td><td>{party(d)?.name}</td><td className={d.daysLate ? 'late' : ''}>{date(d.dueDate)}</td>
            <td className="n">{price(d.total)} {d.currency}</td><td className="n"><b>{price(d.open)} {d.currency}</b></td>
            <td><span className={`tag ${d.open <= 0 ? 'good' : d.daysLate ? 'bad' : 'warn'}`}>{d.open <= 0 ? t('money.paid') : d.daysLate ? t('money.daysLate', { n: d.daysLate }) : d.open < d.total ? t('money.partPaid') : t('money.unpaid')}</span></td>
            <td className="n buttons">{d.kind === 'Bill' && d.open === d.total && <><button onClick={() => onBill(d)}>{t('edit')}</button><button onClick={() => setCancelling(d)}>{t('money.cancel')}</button></>}
              {d.open > 0 && <button onClick={() => onPay(d, d)}>{t(customers ? 'money.received' : 'money.paidOut')}</button>}</td></tr>))}
      </Table>
      {cancelling && <Confirm title={cancelling.number} text={t('money.cancelBillHint')} submit={t('money.cancel')} run={() => call('POST', `/money/bills/${cancelling.id}/cancel`)} onClose={() => setCancelling(undefined)} onDone={() => { setCancelling(undefined); reload() }} />}
    </>
  )
}

function BillForm({ bill, onClose, onDone }: { bill: BillBody & { id?: number }; onClose: () => void; onDone: () => void }) {
  const { t, meta } = useApp()
  const customer = bill.customerId !== null
  const list = (customer ? meta.customers : meta.suppliers).filter(x => x.active || x.id === (bill.customerId ?? bill.supplierId))
  const fields: FieldSpec<BillBody>[] = [
    { key: customer ? 'customerId' : 'supplierId', label: t(customer ? 'customer' : 'supplier'), options: list.map(x => [x.id, x.name]), when: () => !bill.purchaseOrderId && !bill.subcontractId },
    { key: 'number', label: t('money.number'), hint: customer ? t('money.debtHint') : undefined }, { key: 'date', label: t('date'), type: 'date' }, { key: 'dueDate', label: t('money.due'), type: 'date' },
    { key: 'currency', label: t('currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) }, { key: 'net', label: t('money.net'), type: 'number', step: 0.01 }, { key: 'vat', label: t('money.vat'), type: 'number', step: 0.01 }, { key: 'note', label: t('money.note'), optional: true },
  ]
  return <RecordForm title={bill.id ? bill.number : t(customer ? 'money.newDebt' : 'money.newBill')} start={bill} fields={fields} onClose={onClose} onDone={onDone} save={v => (bill.id ? call('PUT', `/money/bills/${bill.id}`, v) : call('POST', '/money/bills', v))} />
}

type Uses = Record<string, { amount: number; taken: number }>
const useList = (uses: Uses) => Object.entries(uses).filter(([, u]) => u.amount > 0).map(([key, u]) => ({ kind: key.split('/')[0], id: Number(key.split('/')[1]), ...u }))
const key = (d: MoneyDocument) => `${d.kind}/${d.id}`

/** Chooses which invoices a payment settles. An invoice in another currency has its own field for the money taken. */
function Settle({ data, party, currency, free, uses, set }: { data: MoneyState; party: Party; currency: string; free: number; uses: Uses; set: (u: Uses) => void }) {
  const { t, price, date } = useApp()
  const open = data.documents.filter(d => same(d, party) && d.open > 0)
  const rate = (d: MoneyDocument) => (d.currency === currency ? 1 : (data.rates[d.currency] ?? 0) / (data.rates[currency] || 1))
  const left = cents(free - useList(uses).reduce((s, u) => s + u.taken, 0))
  const oldestFirst = () => {
    let rest = free
    const next: Uses = {}
    for (const d of open.filter(d => d.currency === currency)) {
      const amount = cents(Math.min(rest, d.open))
      if (amount <= 0) break
      next[key(d)] = { amount, taken: amount }
      rest -= amount
    }
    set(next)
  }
  if (open.length === 0) return <p className="muted full">{t('money.nothingOpen')}</p>
  return (
    <div className="full">
      <div className="title"><h3>{t('money.settles')}</h3><button type="button" onClick={oldestFirst}>{t('money.oldestFirst')}</button></div>
      <Table head={[t('money.document'), t('money.due'), '#' + t('money.left'), '#' + t('money.settle'), ...(open.some(d => d.currency !== currency) ? [`#${t('money.taken')} (${currency})`] : [])]}>
        {open.map(d => {
          const u = uses[key(d)] ?? { amount: 0, taken: 0 }
          return (
            <tr key={key(d)} className="entry"><td><b>{d.number}</b></td><td className={d.daysLate ? 'late' : ''}>{date(d.dueDate)}</td><td className="n">{price(d.open)} {d.currency}</td>
              <td className="n"><NumberInput label={`${t('money.settle')} ${d.number}`} value={u.amount} max={d.open} step={0.01} onChange={amount => set({ ...uses, [key(d)]: { amount, taken: cents(amount * rate(d)) } })} /></td>
              {d.currency !== currency && <td className="n"><NumberInput label={`${t('money.taken')} ${d.number}`} value={u.taken} step={0.01} onChange={taken => set({ ...uses, [key(d)]: { ...u, taken } })} /></td>}</tr>)
        })}
      </Table>
      <p className={left < 0 ? 'problem' : 'muted'}>{left < 0 ? t('money.tooMuch', { n: price(-left), c: currency }) : t('money.rest', { n: price(left), c: currency })}</p>
    </div>
  )
}

function PaymentForm({ data, party, document: d, onClose, onDone }: { data: MoneyState; party: Party; document?: MoneyDocument; onClose: () => void; onDone: () => void }) {
  const { t, meta, dynamic } = useApp()
  const customer = party.customerId !== null
  const [v, setValue] = useState({ partyId: (party.customerId ?? party.supplierId)!, refund: false, date: meta.today, amount: d?.open ?? 0, currency: d?.currency ?? 'TRY', method: 'Transfer', reference: '', note: '' })
  const [uses, setUses] = useState<Uses>(d ? { [key(d)]: { amount: d.open, taken: d.open } } : {})
  const set = (x: typeof v) => {
    // Another party or currency makes the chosen invoices wrong.
    if (x.partyId !== v.partyId || x.currency !== v.currency) setUses({})
    else if (d && x.amount !== v.amount && Object.keys(uses).length === 1 && uses[key(d)]) { const amount = Math.min(x.amount, d.open); setUses({ [key(d)]: { amount, taken: amount } }) }
    setValue(x)
  }
  const chosen: Party = customer ? { customerId: v.partyId, supplierId: null } : { customerId: null, supplierId: v.partyId }
  const list = (customer ? meta.customers : meta.suppliers).filter(x => x.active || x.id === v.partyId)
  const save = () => call('POST', '/money/payments', { ...chosen, incoming: customer !== v.refund, date: v.date, amount: v.amount, currency: v.currency, method: v.method, reference: v.reference, note: v.note, uses: v.refund ? [] : useList(uses) })
  const fields: FieldSpec<typeof v>[] = [
    { key: 'partyId', label: t(customer ? 'customer' : 'supplier'), options: list.map(x => [x.id, x.name]) }, { key: 'date', label: t('date'), type: 'date', max: meta.today },
    { key: 'amount', label: t('money.amount'), type: 'number', step: 0.01 }, { key: 'currency', label: t('currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) },
    { key: 'method', label: t('money.method'), options: ['Transfer', 'Cash', 'Card', 'Cheque', 'ReturnInvoice', 'Other'].map(m => [m, dynamic('money.method.' + m)]) }, { key: 'reference', label: t('money.reference'), hint: t('money.referenceHint'), optional: true },
    { key: 'note', label: t('money.note'), optional: true }, { key: 'refund', label: t(customer ? 'money.refundOut' : 'money.refundIn'), type: 'check' },
  ]
  return (
    <Dialog wide title={t(customer ? 'money.received' : 'money.paidOut')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await save(); onDone() }}>
        <Fields value={v} set={set} fields={fields} />
        {!v.refund && v.partyId > 0 && <Settle data={data} party={chosen} currency={v.currency} free={v.amount} uses={uses} set={setUses} />}
      </Form>
    </Dialog>
  )
}

function Payments({ data, reload }: { data: MoneyState; reload: () => void }) {
  const { t, price, date, dynamic } = useApp()
  const [settling, setSettling] = useState<Payment>()
  const [cancelling, setCancelling] = useState<Payment>()
  const action = useAction()
  return (
    <>
      <h2>{t('money.payments')}</h2>
      {action.problem}
      <Table head={[t('money.payment'), t('money.party'), '#' + t('money.in'), '#' + t('money.out'), t('money.settles'), '']}>
        {data.payments.map(p => (
          <tr key={p.id}><td><b className={p.cancelledOn ? 'old' : ''}>{p.number}</b><small>{date(p.date)} · {dynamic('money.method.' + p.method)}{p.reference && ` · ${p.reference}`}</small><small>{[p.createdBy, p.note].filter(Boolean).join(' · ')}</small></td><td>{p.party}</td>
            {[true, false].map(side => <td key={String(side)} className={'n' + (p.cancelledOn ? ' old' : '')}>{p.incoming === side && `${price(p.amount)} ${p.currency}`}</td>)}
            <td>{p.cancelledOn ? <><span className="tag bad">{t('money.cancelled')}</span><small>{p.cancelReason}</small></> : <>
              {p.uses.map(u => <p key={u.id} className="row"><span>{u.document}: {price(u.amount)}{u.taken !== u.amount && ` (${price(u.taken)} ${p.currency})`}</span><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/money/uses/${u.id}`); reload() })}>{t('money.release')}</button></p>)}
              {p.free > 0 && <span className="tag warn">{t('money.advance')}: {price(p.free)} {p.currency}</span>}</>}</td>
            <td className="n buttons">{!p.cancelledOn && <>{p.free > 0 && <button onClick={() => setSettling(p)}>{t('money.useAdvance')}</button>}<button onClick={() => setCancelling(p)}>{t('money.cancel')}</button></>}</td></tr>))}
      </Table>
      {settling && <UseAdvance data={data} payment={settling} onClose={() => setSettling(undefined)} onDone={() => { setSettling(undefined); reload() }} />}
      {cancelling && <RecordForm title={`${t('money.cancel')}: ${cancelling.number}`} start={{ reason: '' }} submit={t('money.cancel')} fields={[{ key: 'reason', label: t('supply.reason'), hint: t('money.cancelHint') }]}
        save={v => call('POST', `/money/payments/${cancelling.id}/cancel`, v)} onClose={() => setCancelling(undefined)} onDone={() => { setCancelling(undefined); reload() }} />}
    </>
  )
}

function UseAdvance({ data, payment: p, onClose, onDone }: { data: MoneyState; payment: Payment; onClose: () => void; onDone: () => void }) {
  const { t } = useApp()
  const [uses, setUses] = useState<Uses>({})
  return (
    <Dialog wide title={`${t('money.useAdvance')}: ${p.number}`} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/money/payments/${p.id}/uses`, useList(uses)); onDone() }}><Settle data={data} party={p} currency={p.currency} free={p.free} uses={uses} set={setUses} /></Form>
    </Dialog>
  )
}

function Forecast({ data }: { data: MoneyState }) {
  const { t, money, date } = useApp()
  const max = Math.max(1, ...data.forecast.flatMap(w => [w.in, w.out]))
  const bar = (n: number) => <div className="meter" aria-hidden><i style={{ width: `${(n / max) * 100}%` }} /></div>
  let total = 0
  return (
    <>
      <h2>{t('money.forecast')}</h2><p className="muted">{t('money.forecastHint')}</p>
      <Table head={[t('calendar.week'), t('money.comesIn'), '#TRY', t('money.goesOut'), '#TRY', '#' + t('money.netWeek'), '#' + t('money.running')]}>
        {data.forecast.map((w, i) => {
          total += w.in - w.out
          return <tr key={w.weekStart}><td className="nowrap">{date(w.weekStart)}{i === 0 && <small>{t('money.withOverdue')}</small>}</td><td className="flow">{bar(w.in)}</td><td className="n">{money(w.in)}</td><td className="flow">{bar(w.out)}</td><td className="n">{money(w.out)}</td><td className={'n' + (w.in < w.out ? ' late' : '')}>{money(w.in - w.out)}</td><td className={'n' + (total < 0 ? ' late' : '')}><b>{money(total)}</b></td></tr>
        })}
      </Table>
    </>
  )
}

interface Entry { date: string; kind: string; number: string; currency: string; amount: number }

function Statement({ party, onClose }: { party: Party; onClose: () => void }) {
  const { t, price, date, dynamic, lang } = useApp()
  const name = useParty()(party)?.name ?? ''
  const query = party.customerId !== null ? `customerId=${party.customerId}` : `supplierId=${party.supplierId}`
  const { data, error } = useData<Entry[]>(`/money/statement?${query}`)
  const file = (format: string) => `/api/money/statement/document.${format}?${query}&lang=${lang}`
  return (
    <Dialog wide title={`${t('money.statement')}: ${name}`} onClose={onClose}>
      {!data ? <Loading error={error} /> : <>
        <p className="files"><a href={file('pdf')}>PDF</a><a href={file('docx')}>Word</a></p>
        {[...new Set(data.map(e => e.currency))].sort().map(c => {
          let balance = 0
          return (
            <section key={c}><h3>{c}</h3><Table head={[t('date'), t('money.entry'), t('money.document'), '#' + t('money.owed'), '#' + t('money.paid'), '#' + t('money.balance')]}>
              {data.filter(e => e.currency === c).map((e, i) => { balance += e.amount; return <tr key={i}><td>{date(e.date)}</td><td>{dynamic('money.kind.' + e.kind)}</td><td>{e.number}</td><td className="n">{e.amount > 0 && price(e.amount)}</td><td className="n">{e.amount < 0 && price(-e.amount)}</td><td className="n"><b>{price(balance)}</b></td></tr> })}
            </Table></section>)
        })}
        <p className="muted">{t(party.customerId !== null ? 'money.customerNote' : 'money.supplierNote')}</p></>}
    </Dialog>
  )
}
