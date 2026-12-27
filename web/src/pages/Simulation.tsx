import { useEffect, useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { PriceHint } from '../prices'
import type { Cost, Mode, Quote, QuoteBody } from '../types'
import { addDays, costParts, Field, ItemName, Loading, NumberInput, Table, useHash } from '../ui'
import { useProducts, useSaleFields } from './Orders'
import { emptyQuote, QuoteForm } from './Quotes'
import { Tile } from './Reports'

interface Side { lines: { unitCost: number; suggestedPrice: number; marginPct: number | null }[]; cost: Cost; deliveryTry: number; dutyTry: number; revenueTry: number; profitTry: number; marginPct: number | null }
interface PartOption { supplierPartId: number; routeId: number; supplierName: string; mode: Mode; totalDays: number; inPlan: boolean; listPrice: { price: number; currency: string } | null; currency: string | null }
interface Part { itemId: number; quantity: number; costBefore: number | null; costAfter: number | null; purchaseUnit: string; options: PartOption[] }
interface Result { today: Side | null; todayProblem: string | null; simulated: Side | null; simulatedProblem: string | null; parts: Part[] }

/** What the user changed for one part. Empty values keep what the plan uses. */
interface PartChange { option?: string; price?: number; currency?: string }
type Start = QuoteBody & { id?: number; number?: string }

const noChange = { rates: {} as Record<string, number>, materialPct: 0, freightPct: 0, labourPct: 0, subcontractPct: 0, overheadPct: 0, parts: {} as Record<number, PartChange> }
const optionKey = (o: PartOption) => `${o.supplierPartId}:${o.routeId}`

export function SimulationPage() {
  const { t, meta, can } = useApp()
  const quotes = useData<Quote[]>(can('CreateOrders') ? '/quotes' : null)
  const id = Number(useHash()[1]) || 0
  if (id && can('CreateOrders') && !quotes.data) return <Loading error={quotes.error} />
  const quote = quotes.data?.find(q => q.id === id)
  // A quote that was already sent stays as it is. The simulation leads to a new one.
  const start: Start = !quote ? emptyQuote(meta) : quote.status === 'Draft' ? quote
    : { ...quote, id: undefined, number: undefined, validUntil: addDays(meta.today, 30), deliveryDate: quote.deliveryDate < meta.today ? addDays(meta.today, 60) : quote.deliveryDate }
  return (
    <>
      <div className="title"><h1>{t('nav.simulation')}</h1></div>
      <p className="muted">{t('simulation.hint')}</p>
      {quotes.data && <div className="filters"><Field label={t('simulation.from')}><select value={quote?.id ?? ''} onChange={e => { location.hash = `#/simulation/${e.target.value}` }}>
        <option value="">{t('simulation.own')}</option>{quotes.data.map(q => <option key={q.id} value={q.id}>{q.number} · {q.customer}</option>)}</select></Field></div>}
      <Simulation key={quote?.id ?? 0} start={start} fromQuote={!!quote} />
    </>
  )
}

function Simulation({ start, fromQuote }: { start: Start; fromQuote: boolean }) {
  const { t, num, money, percent, price, meta, can, error, dynamic, unit, items } = useApp()
  const products = useProducts()
  const { currencies } = useSaleFields()
  const [q, setQuote] = useState(start)
  const [typed, setTyped] = useState(() => start.lines.map(l => l.unitPrice > 0))
  const [target, setTarget] = useState(25)
  const [change, setChange] = useState(noChange)
  const [result, setResult] = useState<Result>()
  const [problem, setProblem] = useState<unknown>()
  const [quoting, setQuoting] = useState(false)

  const line = (i: number, value: Partial<QuoteBody['lines'][0]>) => setQuote(x => ({ ...x, lines: x.lines.map((l, n) => (n === i ? { ...l, ...value } : l)) }))
  const part = (id: number, value: PartChange) => setChange(x => ({ ...x, parts: { ...x.parts, [id]: { ...x.parts[id], ...value } } }))

  const ready = q.lines.length > 0 && q.lines.every(l => l.itemId && l.quantity > 0)
  const { parts, rates, ...percentages } = change
  const body = ready ? JSON.stringify({
    currency: q.currency, terms: q.terms, originCharges: q.originCharges, freight: q.freight, insurance: q.insurance, importDutyPct: q.importDutyPct, importFees: q.importFees, lines: q.lines, targetMarginPct: target, ...percentages,
    rates: Object.fromEntries(Object.entries(rates).filter(([c, n]) => n !== meta.rates[c])),
    parts: Object.entries(parts).filter(([, p]) => p.option || p.price !== undefined).map(([id, p]) => {
      const [supplierPartId, routeId] = p.option?.split(':').map(Number) ?? []
      return { itemId: Number(id), supplierPartId, routeId, price: p.price, currency: p.price === undefined ? undefined : p.currency ?? 'TRY' }
    }),
  }) : null
  useEffect(() => {
    if (!body) { setResult(undefined); setProblem(undefined); return }
    let live = true
    const wait = setTimeout(() => call<Result>('POST', '/cost-simulation', JSON.parse(body)).then(r => { if (live) { setResult(r); setProblem(undefined) } }, e => { if (live) setProblem(e) }), 300)
    return () => { live = false; clearTimeout(wait) }
  }, [body])

  const { today, simulated } = result ?? {}
  // While a new answer is on its way, a line that was just added has no numbers yet.
  const both = (value: (s: Side) => string | undefined, bad?: (s: Side) => boolean) => <td className="n">{simulated && value(simulated) && <b className={bad?.(simulated) ? 'late' : ''}>{value(simulated)}</b>}{today && value(today) && <small>{t('simulation.now', { n: value(today)! })}</small>}</td>
  const share = (n: number | null | undefined) => (n === undefined ? undefined : n === null ? '–' : percent(n / 100))
  const signed = (n: number) => (Math.round(n) > 0 ? '+' : '') + money(Math.round(n) || 0)
  const row = (key: string, label: string, of: (s: Side) => number, sum = false) => {
    if (!of(simulated!) && !(today && of(today))) return null
    return <tr key={key} className={sum ? 'sum' : ''}><td>{label}</td><td className="n">{today ? money(of(today)) : '–'}</td><td className="n">{money(of(simulated!))}</td><td className="n">{today ? signed(of(simulated!) - of(today)) : '–'}</td></tr>
  }
  const total = (s: Side) => s.cost.total + s.deliveryTry + s.dutyTry
  const pct = (key: 'materialPct' | 'freightPct' | 'labourPct' | 'subcontractPct' | 'overheadPct', hint?: string) =>
    <Field label={t(`simulation.${key}`)} hint={hint}><NumberInput min={-100} max={1000} value={change[key]} onChange={n => setChange({ ...change, [key]: n })} /></Field>

  return (
    <>
      <Table head={[t('product'), '#' + t('quantity'), `#${t('orders.unitPrice')} (${q.currency})`, `#${t('quotes.unitCost')} (${q.currency})`, '#' + t('orders.margin'), '#' + t('simulation.priceFor', { n: num(target) }), '']}>
        {q.lines.map((l, i) => (
          <tr key={i} className="entry"><td><select aria-label={t('product')} value={l.itemId || ''} onChange={e => line(i, { itemId: Number(e.target.value) })}><option value="" />{products(l.itemId).map(([id, label]) => <option key={id} value={id}>{label}</option>)}</select></td>
            <td className="n"><NumberInput label={t('quantity')} value={l.quantity} onChange={quantity => line(i, { quantity })} /></td>
            <td className="n"><NumberInput label={t('orders.unitPrice')} value={l.unitPrice} onChange={unitPrice => { setTyped(typed.map((x, n) => x || n === i)); line(i, { unitPrice }) }} />
              {can('CreateOrders') && <PriceHint itemId={l.itemId} customerId={q.customerId} quantity={l.quantity} currency={q.currency} price={l.unitPrice} typed={typed[i]} onPrice={unitPrice => line(i, { unitPrice })} />}</td>
            {both(s => s.lines[i] && price(s.lines[i].unitCost))}{both(s => share(s.lines[i]?.marginPct), s => (s.lines[i]?.marginPct ?? 0) < 0)}{both(s => s.lines[i] && price(s.lines[i].suggestedPrice))}
            <td>{q.lines.length > 1 && <button onClick={() => { setTyped(typed.filter((_, n) => n !== i)); setResult(undefined); setQuote({ ...q, lines: q.lines.filter((_, n) => n !== i) }) }}>{t('remove')}</button>}</td></tr>))}
      </Table>
      <div className="title spaced"><button onClick={() => { setTyped([...typed, false]); setQuote({ ...q, lines: [...q.lines, { itemId: 0, quantity: 10, unitPrice: 0 }] }) }}>{t('quotes.addLine')}</button>
        <span className="inline"><Field label={t('currency')}><select value={q.currency} onChange={e => setQuote({ ...q, currency: e.target.value })}>{currencies.map(([c, label]) => <option key={c} value={c}>{label}</option>)}</select></Field>
          <Field label={t('quotes.target')}><NumberInput value={target} max={99} onChange={setTarget} /></Field>
          <button disabled={!simulated || simulated.lines.length !== q.lines.length} onClick={() => { setTyped(q.lines.map(() => true)); setQuote({ ...q, lines: q.lines.map((l, i) => ({ ...l, unitPrice: simulated!.lines[i].suggestedPrice })) }) }}>{t('simulation.usePrices')}</button>
          {can('CreateOrders') && <button className="primary" disabled={!ready} onClick={() => setQuoting(true)}>{q.number ? t('simulation.updateQuote', { n: q.number }) : t('simulation.makeQuote')}</button>}</span></div>
      {fromQuote && <p className="muted">{t('simulation.delivery', { t: q.terms })}</p>}

      <div className="title"><h2>{t('simulation.whatIf')}</h2><button onClick={() => setChange(noChange)}>{t('simulation.reset')}</button></div>
      <div className="fields">
        {meta.currencies.filter(c => meta.rates[c]).map(c => <Field key={c} label={t('simulation.rate', { c })} hint={t('simulation.now', { n: num(meta.rates[c], 4) })}><NumberInput value={rates[c] ?? meta.rates[c]} onChange={n => setChange({ ...change, rates: { ...rates, [c]: n } })} /></Field>)}
        {pct('materialPct', t('simulation.materialHint'))}{pct('freightPct')}{pct('labourPct')}{pct('subcontractPct')}{pct('overheadPct')}
      </div>

      {problem !== undefined && <p className="problem" role="alert">{error(problem)}</p>}
      {result?.todayProblem && <p className="answer warn">{t('simulation.todayMissing')} ({result.todayProblem})</p>}
      {result?.simulatedProblem && <p className="answer warn" role="alert">{t('simulation.missing')} ({result.simulatedProblem})</p>}
      {simulated && <dl className="tiles spaced">
        <Tile label={t('orders.margin')} value={share(simulated.marginPct)!} note={today ? t('simulation.now', { n: share(today.marginPct)! }) : undefined} />
        <Tile label={t('simulation.profit')} value={simulated.marginPct === null ? '–' : money(simulated.profitTry)} note={today && today.marginPct !== null ? t('simulation.now', { n: money(today.profitTry) }) : undefined} />
        <Tile label={t('simulation.cost')} value={money(total(simulated))} note={today ? t('simulation.now', { n: money(total(today)) }) : undefined} />
      </dl>}

      {result && result.parts.length > 0 && <><h2>{t('simulation.parts')}</h2><p className="muted">{t('simulation.partsHint')}</p>
        <Table head={[t('items.part'), '#' + t('quantity'), `#${t('simulation.today')} (TRY)`, `#${t('simulation.simulated')} (TRY)`, '#' + t('simulation.difference'), t('supplier'), t('price')]}>
          {result.parts.map(p => {
            const mine = parts[p.itemId] ?? {}
            const plan = p.options.find(o => o.inPlan)
            const chosen = p.options.find(o => optionKey(o) === mine.option) ?? plan
            const currency = mine.currency ?? chosen?.currency ?? 'TRY'
            const label = t('simulation.newPrice', { u: unit(p.purchaseUnit) })
            return (
              <tr key={p.itemId}><td><ItemName id={p.itemId} /></td><td className="n">{num(p.quantity)} {unit(items.get(p.itemId)?.stockUnit ?? '')}</td>
                <td className="n">{p.costBefore === null ? '–' : money(p.costBefore)}</td><td className="n">{p.costAfter === null ? '–' : money(p.costAfter)}</td>
                <td className="n">{p.costBefore !== null && p.costAfter !== null && Math.round(p.costAfter - p.costBefore) !== 0 && <b>{signed(p.costAfter - p.costBefore)}</b>}</td>
                <td>{p.options.length === 0 ? <span className="muted">{t('simulation.noSupplier')}</span> : <select aria-label={t('supplier')} value={chosen ? optionKey(chosen) : ''} onChange={e => part(p.itemId, { option: plan && e.target.value === optionKey(plan) ? undefined : e.target.value })}>
                  {!chosen && <option value="" />}{p.options.map(o => <option key={optionKey(o)} value={optionKey(o)}>{o.supplierName} · {dynamic('mode.' + o.mode)} · {o.totalDays} {t('days')}</option>)}</select>}</td>
                <td><Field label={label} hint={chosen?.listPrice ? t('simulation.listPrice', { n: `${price(chosen.listPrice.price)} ${chosen.listPrice.currency}` }) : undefined}><span className="inline">
                  <input className="count" type="number" min={0} step="any" value={mine.price ?? ''} onChange={e => part(p.itemId, e.target.value === '' ? { price: undefined, currency: undefined } : { price: Number(e.target.value), currency })} />
                  <select aria-label={t('currency')} value={currency} onChange={e => part(p.itemId, { currency: e.target.value })}>{currencies.map(([c]) => <option key={c} value={c}>{c}</option>)}</select></span></Field></td></tr>)
          })}
        </Table></>}

      {simulated && <><h2>{t('simulation.breakdown')}</h2>
        <Table head={[t('simulation.costs'), '#' + t('simulation.today'), '#' + t('simulation.simulated'), '#' + t('simulation.difference')]}>
          {[...costParts.map(p => row(p, t(`cost.${p}`), s => s.cost[p])), row('delivery', t('simulation.charges'), s => s.deliveryTry), row('duty', t('sell.importDuty'), s => s.dutyTry), row('total', t('total'), total, true),
            row('revenue', t('orders.revenue'), s => s.revenueTry), simulated.marginPct !== null && row('profit', t('orders.margin'), s => s.profitTry, true)]}
        </Table></>}
      {quoting && <QuoteForm quote={q} onClose={() => setQuoting(false)} onDone={() => { location.hash = '#/quotes' }} />}
    </>
  )
}
