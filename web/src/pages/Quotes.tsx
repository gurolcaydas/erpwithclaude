import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { PriceHint } from '../prices'
import type { Meta, Quote, QuoteBody } from '../types'
import { addDays, Confirm, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, Table, useAction, type FieldSpec } from '../ui'
import { useProducts, useSaleFields } from './Orders'

const colours = { Draft: 'warn', Sent: 'good', Accepted: 'good', Declined: 'bad' }

export const emptyQuote = (meta: Meta): QuoteBody => ({
  customerId: 0, validUntil: addDays(meta.today, 30), currency: 'TRY', deliveryDate: addDays(meta.today, 60), deliveryDays: 2, terms: 'EXW', originCharges: 0, freight: 0, insurance: 0, importDutyPct: 0, importFees: 0, note: '',
  lines: [{ itemId: 0, quantity: 10, unitPrice: 0 }],
})

export function QuotesPage() {
  const { t, date, num, price, lang, meta, dynamic, can } = useApp()
  const { data, error, reload } = useData<Quote[]>('/quotes')
  const [editing, setEditing] = useState<QuoteBody & { id?: number; number?: string }>()
  const [accepting, setAccepting] = useState<Quote>()
  const action = useAction()
  if (!data) return <Loading error={error} />
  const status = (q: Quote, status: string) => action.run(async () => { await call('POST', `/quotes/${q.id}/status`, { status }); reload() })
  return (
    <>
      <div className="title"><h1>{t('nav.quotes')}</h1><button className="primary" onClick={() => setEditing(emptyQuote(meta))}>{t('quotes.new')}</button></div>
      {action.problem}
      <Table head={[t('quotes.quote'), t('product'), '#' + t('total'), t('quotes.validUntil'), t('quotes.delivery'), t('status'), '']}>
        {data.map(q => {
          const expired = q.validUntil < meta.today && (q.status === 'Draft' || q.status === 'Sent')
          const mail = `mailto:${q.email}?subject=${encodeURIComponent(q.number)}&body=${encodeURIComponent(t('quotes.emailBody', { n: q.number, d: date(q.validUntil) }))}`
          return (
            <tr key={q.id}><td><b>{q.number}</b><small>{q.customer}</small><small>{date(q.date)} · {q.createdBy}</small></td>
              <td>{q.lines.map((l, i) => <div key={i}><ItemName id={l.itemId} /><small>{num(l.quantity)} × {price(l.unitPrice)} {q.currency}</small></div>)}</td>
              <td className="n"><b>{price(q.lines.reduce((s, l) => s + l.quantity * l.unitPrice, 0))} {q.currency}</b><small>{q.terms}</small></td>
              <td className={expired ? 'late' : ''}>{date(q.validUntil)}{expired && <small className="late">{t('quotes.expired')}</small>}</td><td>{date(q.deliveryDate)}</td>
              <td><span className={`tag ${colours[q.status]}`}>{dynamic('quotes.' + q.status)}</span>{q.orders.map(o => <small key={o}>{o}</small>)}</td>
              <td className="n buttons wrap">
                <span className="files"><a href={`/api/quotes/${q.id}/document.pdf?lang=${lang}`}>PDF</a><a href={`/api/quotes/${q.id}/document.docx?lang=${lang}`}>Word</a><a href={mail} title={t('supply.emailHint')}>{t('supply.email')}</a>{can('ViewCosts') && <a href={`#/simulation/${q.id}`}>{t('simulation.open')}</a>}</span>
                {q.status === 'Draft' && <><button onClick={() => setEditing(q)}>{t('edit')}</button><button disabled={action.busy} onClick={() => status(q, 'Sent')}>{t('quotes.markSent')}</button></>}
                {q.status === 'Sent' && <><button disabled={action.busy} onClick={() => status(q, 'Draft')}>{t('quotes.reopen')}</button><button disabled={action.busy} onClick={() => status(q, 'Declined')}>{t('quotes.markDeclined')}</button>
                  {!expired && <button className="primary" onClick={() => setAccepting(q)}>{t('quotes.accept')}</button>}</>}
                {q.status === 'Declined' && <button disabled={action.busy} onClick={() => status(q, 'Draft')}>{t('quotes.reopen')}</button>}</td></tr>
          )
        })}
      </Table>
      {editing && <QuoteForm quote={editing} onClose={() => setEditing(undefined)} onDone={() => { setEditing(undefined); reload() }} />}
      {accepting && <Confirm title={`${t('quotes.accept')}: ${accepting.number}`} text={t('quotes.acceptHint', { n: accepting.lines.length })} submit={t('quotes.accept')} run={() => call('POST', `/quotes/${accepting.id}/accept`)} onClose={() => setAccepting(undefined)} onDone={() => { setAccepting(undefined); reload() }} />}
    </>
  )
}

interface Price { lines: { costTry: number; unitCost: number; suggestedPrice: number; marginPct: number | null }[]; expectedDate: string; safeDate: string; delays: { number: string; customer: string; before: string; after: string }[] }

export function QuoteForm({ quote, onClose, onDone }: { quote: QuoteBody & { id?: number; number?: string }; onClose: () => void; onDone: () => void }) {
  const { t, num, percent, date, meta, can } = useApp()
  const sale = useSaleFields()
  const products = useProducts()
  const [q, setQuote] = useState<QuoteBody>(quote)
  const [typed, setTyped] = useState(() => quote.lines.map(l => l.unitPrice > 0))
  const [margin, setMargin] = useState(25)
  const [price, setPrice] = useState<Price>()
  const action = useAction()
  // Numbers from an older version of the quote would mislead, so they go away with every change.
  const set = (x: QuoteBody) => { setQuote(x); setPrice(undefined) }
  const line = (i: number, change: Partial<QuoteBody['lines'][0]>) => set({ ...q, lines: q.lines.map((l, n) => (n === i ? { ...l, ...change } : l)) })
  const calculate = (body: QuoteBody) => call<Price>('POST', '/quotes/price', { quote: body, targetMarginPct: margin })
  const useSuggested = () => action.run(async () => {
    const body = { ...q, lines: q.lines.map((l, i) => ({ ...l, unitPrice: price!.lines[i].suggestedPrice })) }
    setQuote(body)
    setTyped(body.lines.map(() => true))
    setPrice(await calculate(body))
  })
  const fields: FieldSpec<QuoteBody>[] = [
    { key: 'customerId', label: t('customer'), options: sale.customers(q.customerId) }, { key: 'validUntil', label: t('quotes.validUntil'), type: 'date', from: meta.today }, { key: 'deliveryDate', label: t('quotes.delivery'), type: 'date', from: meta.today },
    { key: 'currency', label: t('currency'), options: sale.currencies }, { key: 'terms', label: t('orders.terms'), options: sale.terms }, { key: 'deliveryDays', label: t('orders.deliveryDays'), type: 'number', step: 1 },
  ]
  const ready = q.lines.every(l => l.itemId && l.quantity > 0) && !!q.deliveryDate
  return (
    <Dialog wide title={quote.number ?? t('quotes.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await (quote.id ? call('PUT', `/quotes/${quote.id}`, q) : call('POST', '/quotes', q)); onDone() }}>
        <Fields value={q} set={v => set(v.customerId === q.customerId ? v : { ...v, currency: meta.customers.find(c => c.id === v.customerId)?.currency ?? v.currency })} fields={fields} />
        <div className="full">
          <Table head={[t('product'), '#' + t('quantity'), `#${t('orders.unitPrice')} (${q.currency})`, ...(price ? ['#' + t('quotes.unitCost'), '#' + t('quotes.suggested'), '#' + t('orders.margin')] : []), '']}>
            {q.lines.map((l, i) => (
              <tr key={i} className="entry"><td><select required aria-label={t('product')} value={l.itemId || ''} onChange={e => line(i, { itemId: Number(e.target.value) })}><option value="" />{products(l.itemId).map(([id, label]) => <option key={id} value={id}>{label}</option>)}</select></td>
                <td className="n"><NumberInput label={t('quantity')} value={l.quantity} onChange={quantity => line(i, { quantity })} /></td><td className="n"><NumberInput label={t('orders.unitPrice')} value={l.unitPrice} onChange={unitPrice => { setTyped(typed.map((x, n) => x || n === i)); line(i, { unitPrice }) }} />
                  <PriceHint itemId={l.itemId} customerId={q.customerId} quantity={l.quantity} currency={q.currency} price={l.unitPrice} typed={typed[i]} onPrice={unitPrice => { setQuote(x => ({ ...x, lines: x.lines.map((y, n) => (n === i ? { ...y, unitPrice } : y)) })); setPrice(undefined) }} /></td>
                {price && <><td className="n">{num(price.lines[i].unitCost)}</td><td className="n"><b>{num(price.lines[i].suggestedPrice)}</b></td><td className={'n' + ((price.lines[i].marginPct ?? 0) < 0 ? ' late' : '')}>{price.lines[i].marginPct === null ? '–' : percent(price.lines[i].marginPct! / 100)}</td></>}
                <td>{q.lines.length > 1 && <button type="button" onClick={() => { setTyped(typed.filter((_, n) => n !== i)); set({ ...q, lines: q.lines.filter((_, n) => n !== i) }) }}>{t('remove')}</button>}</td></tr>))}
          </Table>
          <div className="title spaced"><button type="button" onClick={() => { setTyped([...typed, false]); set({ ...q, lines: [...q.lines, { itemId: 0, quantity: 10, unitPrice: 0 }] }) }}>{t('quotes.addLine')}</button>
            {can('ViewCosts') && <span className="inline"><Field label={t('quotes.target')}><NumberInput value={margin} max={99} onChange={n => { setMargin(n); setPrice(undefined) }} /></Field>
              <button type="button" disabled={!ready || action.busy} onClick={() => action.run(async () => setPrice(await calculate(q)))}>{t('quotes.calculate')}</button>
              {price && <button type="button" disabled={action.busy} onClick={useSuggested}>{t('quotes.useSuggested')}</button>}</span>}</div>
          {action.problem}
          {price && <section className={'answer ' + (price.expectedDate <= q.deliveryDate && !price.delays.length ? 'good' : 'warn')}>
            <p>{t('quotes.possible', { d: date(price.expectedDate) })} {t('quotes.safe', { d: date(price.safeDate) })}</p>
            {price.delays.length > 0 && <p>{t('quotes.delays')} {price.delays.map(d => `${d.number} ${d.customer}: ${date(d.before)} → ${date(d.after)}`).join('; ')}</p>}</section>}
        </div>
        <fieldset><legend>{t('orders.exportCosts')}</legend><p className="muted">{t('orders.exportHint')}</p><div className="fields"><Fields value={q} set={v => set(v as QuoteBody)} fields={sale.costs as FieldSpec<QuoteBody>[]} /></div></fieldset>
        <div className="full"><Field label={t('quotes.note')}><input value={q.note} onChange={e => setQuote({ ...q, note: e.target.value })} /></Field></div>
      </Form>
    </Dialog>
  )
}
