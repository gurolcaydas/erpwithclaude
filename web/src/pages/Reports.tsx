import { useState, type ReactNode } from 'react'
import { useData } from '../api'
import { languages, useApp } from '../app'
import { ItemName, Loading, Table } from '../ui'

interface Count { deliveries: number; onTime: number }
export interface Report {
  from: string; to: string
  now: { openOrders: number; lateOrders: number; orderBookTry: number; marginTry: number; marginMissing: string[]; stockValueTry: number | null; onHold: number; customersOverdueTry: number | null; suppliersOverdueTry: number | null }
  months: (Count & { month: string; salesTry: number })[]; customers: (Count & { id: number; name: string; salesTry: number })[]; products: { itemId: number; salesTry: number; quantity: number }[]
  suppliers: { name: string; shipments: number; onTime: number; averageDaysLate: number; checked: number; rejected: number; boughtTry: number | null }[]
  quality: { itemId: number; source: string; checked: number; rejected: number }[]; returns: { quantity: number; delivered: number }
  production: { jobs: number; onTime: number; started: number; good: number }; hours: { workCenterId: number; planned: number; worked: number }[]
}

export function ReportsPage() {
  const { t, money, num, date, meta, named, items, dynamic, percent } = useApp()
  const [months, setMonths] = useState(6)
  const { data, error } = useData<Report>(`/reports?months=${months}`)
  if (!data) return <Loading error={error} />
  const share = (part: number, whole: number) => (whole ? percent(part / whole) : '–')
  const raw = (part: number, whole: number) => (whole ? Math.round((part / whole) * 1000) / 10 : '')
  const { now } = data
  const item = (id: number) => items.get(id)?.code ?? ''
  const center = (id: number) => named(meta.workCenters.find(w => w.id === id))
  return (
    <>
      <div className="title"><h1>{t('nav.reports')}</h1></div>
      <h2 className="first">{t('reports.today')}</h2>
      <dl className="tiles">
        <Tile label={t('reports.orderBook')} value={`${money(now.orderBookTry)} TRY`} note={t('reports.openOrders', { n: now.openOrders })} />
        <Tile label={t('reports.margin')} value={`${money(now.marginTry)} TRY`} note={now.marginMissing.length ? t('reports.marginMissing', { n: now.marginMissing.join(', ') }) : share(now.marginTry, now.orderBookTry)} />
        <Tile label={t('reports.lateOrders')} value={num(now.lateOrders)} late={now.lateOrders > 0} link="#/orders" />
        {now.stockValueTry !== null && <Tile label={t('reports.stockValue')} value={`${money(now.stockValueTry)} TRY`} link="#/warehouse" />}
        <Tile label={t('quality.waiting')} value={num(now.onHold)} link="#/quality" />
        {now.customersOverdueTry !== null && <Tile label={t('reports.customersOverdue')} value={`${money(now.customersOverdueTry)} TRY`} late={now.customersOverdueTry > 0} link="#/money" />}
        {now.suppliersOverdueTry !== null && <Tile label={t('reports.suppliersOverdue')} value={`${money(now.suppliersOverdueTry)} TRY`} late={now.suppliersOverdueTry > 0} link="#/money" />}
      </dl>

      <div className="title"><h2>{t('reports.period', { a: date(data.from), b: date(data.to) })}</h2>
        <div className="tabs" role="group" aria-label={t('reports.months')}>{[3, 6, 12].map(n => <button key={n} aria-pressed={n === months} onClick={() => setMonths(n)}>{t('reports.nMonths', { n })}</button>)}</div></div>
      <SalesCharts data={data} />

      <div className="two plain">
        <Section title={t('reports.customers')} file="customers" head={[t('customer'), t('reports.salesTry'), t('reports.deliveries'), t('reports.onTime') + ' %']} rows={data.customers.map(c => [c.name, c.salesTry, c.deliveries, raw(c.onTime, c.deliveries)])}>
          <Table head={[t('customer'), '', '#' + t('reports.salesTry'), '#' + t('reports.onTime')]}>{data.customers.map(c => <tr key={c.id}><td>{c.name}</td><td className="flow"><Bar value={c.salesTry} max={data.customers[0].salesTry} /></td><td className="n">{money(c.salesTry)}</td><td className="n">{share(c.onTime, c.deliveries)}<small>{c.onTime} / {c.deliveries}</small></td></tr>)}</Table></Section>
        <Section title={t('reports.products')} file="products" head={[t('product'), t('quantity'), t('reports.salesTry')]} rows={data.products.map(p => [item(p.itemId), p.quantity, p.salesTry])}>
          <Table head={[t('product'), '', '#' + t('quantity'), '#' + t('reports.salesTry')]}>{data.products.map(p => <tr key={p.itemId}><td><ItemName id={p.itemId} /></td><td className="flow"><Bar value={p.salesTry} max={data.products[0].salesTry} /></td><td className="n">{num(p.quantity)}</td><td className="n">{money(p.salesTry)}</td></tr>)}</Table></Section>
      </div>
      <Section title={t('reports.suppliers')} hint={t('reports.suppliersHint')} file="suppliers" head={[t('supplier'), t('reports.shipments'), t('reports.onTime') + ' %', t('reports.daysLate'), t('quality.rejected') + ' %', t('reports.bought')]}
        rows={data.suppliers.map(s => [s.name, s.shipments, raw(s.onTime, s.shipments), s.averageDaysLate, raw(s.rejected, s.checked), s.boughtTry ?? ''])}>
        <Table head={[t('supplier'), '#' + t('reports.shipments'), '#' + t('reports.onTime'), '#' + t('reports.daysLate'), '#' + t('quality.rejected'), ...(data.suppliers.some(s => s.boughtTry !== null) ? ['#' + t('reports.bought')] : [])]}>
          {data.suppliers.map(s => <tr key={s.name}><td>{s.name}</td><td className="n">{s.shipments}</td><td className="n">{share(s.onTime, s.shipments)}</td><td className="n">{num(s.averageDaysLate, 1)}</td><td className="n">{s.checked ? share(s.rejected, s.checked) : <span className="muted">{t('reports.notChecked')}</span>}</td>{s.boughtTry !== null && <td className="n">{money(s.boughtTry)}</td>}</tr>)}</Table></Section>
      <div className="two plain gap">
        <Section title={t('reports.quality')} hint={t('reports.returned', { n: num(data.returns.quantity), m: num(data.returns.delivered) })} file="quality" head={[t('product'), t('quality.from'), t('reports.checked'), t('quality.rejected'), t('quality.rejected') + ' %']} rows={data.quality.map(q => [item(q.itemId), dynamic('quality.source.' + q.source), q.checked, q.rejected, raw(q.rejected, q.checked)])}>
          <Table head={[t('product'), t('quality.from'), '#' + t('reports.checked'), '#' + t('quality.rejected')]}>{data.quality.map(q => <tr key={`${q.itemId}${q.source}`}><td><ItemName id={q.itemId} /></td><td>{dynamic('quality.source.' + q.source)}</td><td className="n">{num(q.checked)}</td><td className="n">{num(q.rejected)}<small>{share(q.rejected, q.checked)}</small></td></tr>)}</Table></Section>
        <Section title={t('reports.production')} hint={t('reports.jobs', { n: data.production.jobs, m: data.production.onTime })} file="hours" head={[t('jobs.workCenter'), t('reports.plannedHours'), t('jobs.worked')]} rows={data.hours.map(h => [center(h.workCenterId), h.planned, h.worked])}>
          <Table head={[t('jobs.workCenter'), '#' + t('reports.plannedHours'), '#' + t('jobs.worked'), '#' + t('reports.difference')]}>{data.hours.map(h => <tr key={h.workCenterId}><td>{center(h.workCenterId)}</td><td className="n">{num(h.planned, 1)}</td><td className="n">{num(h.worked, 1)}</td><td className={'n' + (h.worked > h.planned * 1.1 ? ' late' : '')}>{h.planned > 0 && `${h.worked > h.planned ? '+' : ''}${percent(h.worked / h.planned - 1)}`}</td></tr>)}</Table></Section>
      </div>
    </>
  )
}

/** Sales and deliveries on time, month by month. */
export function SalesCharts({ data }: { data: Report }) {
  const { t, money, num, percent } = useApp()
  const sum = (of: (m: Report['months'][number]) => number) => data.months.reduce((s, m) => s + of(m), 0)
  const deliveries = sum(m => m.deliveries)
  return (
    <div className="two plain">
      <Columns title={t('reports.sales')} total={`${money(sum(m => m.salesTry))} TRY`} hint={t('reports.salesHint')} rows={data.months.map(m => ({ month: m.month, value: m.salesTry, text: `${num(m.salesTry / 1000, 0)}`, full: `${money(m.salesTry)} TRY` }))} unit={t('reports.thousand')} />
      <Columns title={t('reports.onTime')} total={deliveries ? percent(sum(m => m.onTime) / deliveries) : '–'} hint={t('reports.onTimeHint')} max={100} rows={data.months.map(m => ({ month: m.month, value: m.deliveries ? (m.onTime / m.deliveries) * 100 : null, text: m.deliveries ? percent(m.onTime / m.deliveries, 0) : '–', full: t('reports.ofDeliveries', { n: m.onTime, m: m.deliveries }) }))} />
    </div>
  )
}

export function Tile({ label, value, note, late, link }: { label: string; value: string; note?: string; late?: boolean; link?: string }) {
  return <div><dt>{link ? <a href={link}>{label}</a> : label}</dt><dd className={late ? 'late' : ''}>{value}</dd>{note && <small>{note}</small>}</div>
}

const Bar = ({ value, max }: { value: number; max: number }) => <div className="meter" aria-hidden><i style={{ width: `${max > 0 ? Math.max(0, value / max) * 100 : 0}%` }} /></div>

function Columns({ title, total, hint, unit, rows, max }: { title: string; total: string; hint: string; unit?: string; max?: number; rows: { month: string; value: number | null; text: string; full: string }[] }) {
  const { lang } = useApp()
  const top = max ?? Math.max(1, ...rows.map(r => r.value ?? 0))
  const month = (d: string) => new Date(d + 'T00:00').toLocaleDateString(languages[lang].locale, { month: 'short', year: rows.length > 6 ? '2-digit' : undefined })
  return (
    <section><h3>{title}: {total}</h3><p className="muted">{hint} {unit}</p>
      <div className="columns" role="img" aria-label={rows.map(r => `${month(r.month)}: ${r.full}`).join('; ')}>
        {rows.map(r => <div key={r.month} title={`${month(r.month)}: ${r.full}`}><span>{r.text}</span><i style={{ height: `${((r.value ?? 0) / top) * 150}px` }} /><small>{month(r.month)}</small></div>)}</div></section>
  )
}

function Section({ title, hint, file, head, rows, children }: { title: string; hint?: string; file: string; head: string[]; rows: (string | number)[][]; children: ReactNode }) {
  const { t, lang } = useApp()
  return <section><div className="title"><h3>{title}</h3>{rows.length > 0 && <button onClick={() => save(file, [head, ...rows], lang)}>{t('reports.excel')}</button>}</div>{hint && <p className="muted">{hint}</p>}{children}</section>
}

/** Excel in Türkiye expects semicolons and decimal commas; elsewhere the opposite. */
function save(name: string, rows: (string | number)[][], lang: string) {
  const turkish = lang === 'tr'
  const cell = (v: string | number) => {
    const text = typeof v === 'number' ? (turkish ? String(v).replace('.', ',') : String(v)) : /^[=+\-@]/.test(v) ? `'${v}` : v // a name must not run as a formula
    return `"${text.replaceAll('"', '""')}"`
  }
  const link = document.createElement('a')
  link.href = URL.createObjectURL(new Blob(['\ufeff' + rows.map(r => r.map(cell).join(turkish ? ';' : ',')).join('\r\n')], { type: 'text/csv' }))
  link.download = `${name}.csv`
  link.click()
  URL.revokeObjectURL(link.href)
}
