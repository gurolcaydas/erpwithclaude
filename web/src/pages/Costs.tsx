import { useState } from 'react'
import { call, useData } from '../api'
import { useApp, type Text } from '../app'
import type { Department } from '../types'
import { Confirm, Dialog, Field, Form, Loading, NumberInput, RecordForm, Table, useAction, useHash } from '../ui'
import { Tile } from './Reports'

interface Line { departmentId: number; kind: string; amount: number }
interface Bill { id: number; number: string; party: string; date: string; net: number; currency: string; note: string }
interface Expense { id: number; date: string; departmentId: number; kind: string; amount: number; note: string; createdBy: string }
interface Production { departmentId: number; month: string; own: number; shared: number; spent: number; hours: number; machine: number; overhead: number; notCharged: number; paidHours: number; idleWages: number }
interface Share { id: number; fromDepartmentId: number; toDepartmentId: number; pct: number; validFrom: string; validTo: string | null }
interface Costs {
  from: string; to: string; problems: string[]; companyPct: number
  departments: { departmentId: number; month: string; booked: number; wages: number; parts: number; total: number }[]; production: Production[]; notShared: { departmentId: number; month: string; amountTry: number }[]
  suggested: { departmentId: number; perHourTry: number | null; whenFull: number | null; hours: number; fullHours: number }[]
  rates: { id: number; departmentId: number; perHourTry: number; validFrom: string; validTo: string | null; approvedBy: string }[]; shares: Share[]
  toBook: (Bill & { suggested: Line[] })[]; booked: (Bill & { notExpense: boolean; lines: Line[] })[]; expenses: Expense[]
}
interface ProfitRow { name: string; nameEn: string; customer: string; quantity: number; salesTry: number; productTry: number | null; deliveryTry: number; managementTry: number; profitTry: number | null; basis: string | null; unknown: number; pct: number | null }
interface Profit { from: string; to: string; products: ProfitRow[]; customers: ProfitRow[]; orders: ProfitRow[]; total: ProfitRow; notChargedTry: number; idleWagesTry: number; managementLeftTry: number; netTry: number | null; netPct: number | null; problems: string[] }

const kinds = ['Wages', 'Rent', 'Energy', 'Maintenance', 'Depreciation', 'Transport', 'Insurance', 'Office', 'Services', 'Other']
const tabs: { key: string; label: Text; needs: string }[] = [
  { key: 'profit', label: 'costs.profit', needs: 'ViewCosts' }, { key: 'overhead', label: 'costs.overhead', needs: 'ManageCosts' },
  { key: 'expenses', label: 'costs.expenses', needs: 'ManageCosts' }, { key: 'shares', label: 'costs.shares', needs: 'ManageCosts' },
]
const cents = (n: number) => Math.round(n * 100) / 100
const total = <T,>(list: T[], of: (x: T) => number) => list.reduce((sum, x) => sum + of(x), 0)

export function CostsPage() {
  const { t, can } = useApp()
  const [, asked] = useHash()
  const visible = tabs.filter(x => can(x.needs))
  const tab = (visible.find(x => x.key === asked) ?? visible[0]).key
  const [months, setMonths] = useState(6)
  return (
    <>
      <div className="title"><h1>{t('nav.costs')}</h1>
        <div className="tabs" role="group" aria-label={t('reports.months')}>{[3, 6, 12].map(n => <button key={n} aria-pressed={n === months} onClick={() => setMonths(n)}>{t('reports.nMonths', { n })}</button>)}</div></div>
      {visible.length > 1 && <div className="tabs" role="group" aria-label={t('nav.costs')}>{visible.map(x => <button key={x.key} aria-pressed={x.key === tab} onClick={() => { location.hash = `#/costs/${x.key}` }}>{t(x.label)}</button>)}</div>}
      {tab === 'profit' ? <ProfitTab months={months} /> : <CostTabs tab={tab} months={months} />}
    </>
  )
}

function ProfitTab({ months }: { months: number }) {
  const { t, lang, money, num, percent, date, dynamic } = useApp()
  const [by, setBy] = useState<'products' | 'customers' | 'orders'>('products')
  const { data, error } = useData<Profit>(`/costs/profit?months=${months}`)
  if (!data) return <Loading error={error} />
  const amount = (n: number | null) => (n === null ? '–' : money(n))
  const pct = (r: ProfitRow) => (r.pct === null ? '–' : percent(r.pct / 100))
  const cells = (r: ProfitRow) => <><td className="n">{num(r.quantity)}</td><td className="n">{money(r.salesTry)}{r.unknown !== 0 && r.basis === null && <small>{t('costs.unknown', { n: money(r.unknown) })}</small>}</td><td className="n">{amount(r.productTry)}</td><td className="n">{money(r.deliveryTry)}</td><td className="n">{money(r.managementTry)}</td>
    <td className={'n' + ((r.profitTry ?? 0) < 0 ? ' late' : '')}><b>{amount(r.profitTry)}</b></td><td className={'n' + ((r.pct ?? 0) < 0 ? ' late' : '')}>{pct(r)}</td></>
  const all = data.total
  const less = ([['costs.notChargedTile', data.notChargedTry], ['costs.idleTile', data.idleWagesTry], ['costs.management', data.managementLeftTry]] as const).filter(([, n]) => Math.round(n))
  return (
    <>
      <p className="muted">{t('costs.profitHint')}</p>
      <Problems list={data.problems} />
      <dl className="tiles">
        <Tile label={t('costs.sales')} value={`${money(all.salesTry)} TRY`} note={`${date(data.from)} – ${date(data.to)}`} />
        <Tile label={t('costs.netProfit')} value={`${amount(data.netTry)} TRY`} note={data.netPct === null ? '–' : percent(data.netPct / 100)} late={(data.netTry ?? 0) < 0} />
        <Tile label={t('costs.notChargedTile')} value={`${money(data.notChargedTry)} TRY`} note={t(data.notChargedTry >= 0 ? 'costs.notChargedNote' : 'costs.overChargedNote')} />
        <Tile label={t('costs.idle')} value={`${money(data.idleWagesTry)} TRY`} note={t('costs.idleNote')} />
        {all.unknown > 0 && <Tile label={t('costs.unknownTile')} value={`${money(all.unknown)} TRY`} note={t('costs.unknownNote')} late />}
      </dl>
      <div className="title"><div className="tabs" role="group" aria-label={t('costs.by')}>{(['products', 'customers', 'orders'] as const).map(x => <button key={x} aria-pressed={x === by} onClick={() => setBy(x)}>{t(`costs.${x}`)}</button>)}</div>
        <a href={`/api/costs/profit.xlsx?months=${months}&lang=${lang}`}>{t('reports.excel')}</a></div>
      <Table head={[t(by === 'products' ? 'product' : by === 'customers' ? 'customer' : 'order'), '#' + t('quantity'), '#' + t('costs.sales'), '#' + t('costs.product'), '#' + t('costs.delivery'), '#' + t('costs.management'), '#' + t('costs.profitBefore'), '#%']} empty={data[by].length === 0}>
        {[...data[by].map((r, i) => <tr key={i}><td><b>{lang === 'tr' ? r.name : r.nameEn}</b>{r.customer && <small>{r.customer}</small>}{r.basis && r.basis !== 'Jobs' && <small className={r.basis === 'Missing' ? 'late' : ''}>{dynamic('costs.basis.' + r.basis)}</small>}</td>{cells(r)}</tr>),
          <tr key="sum" className="sum"><td>{t('total')} (TRY)</td>{cells(all)}</tr>,
          ...less.map(([key, n]) => <tr key={key}><td colSpan={6}>{t(key)}</td><td className="n">{money(-n)}</td><td /></tr>),
          <tr key="net" className="sum"><td colSpan={6}>{t('costs.netProfit')} (TRY)</td><td className={'n' + ((data.netTry ?? 0) < 0 ? ' late' : '')}>{amount(data.netTry)}</td><td className={'n' + ((data.netPct ?? 0) < 0 ? ' late' : '')}>{data.netPct === null ? '–' : percent(data.netPct / 100)}</td></tr>]}
      </Table>
    </>
  )
}

function CostTabs({ tab, months }: { tab: string; months: number }) {
  const { data, error, reload } = useData<Costs>(`/costs?months=${months}`)
  if (!data) return <Loading error={error} />
  return <><Problems list={data.problems} />{tab === 'overhead' ? <Overhead data={data} reload={reload} /> : tab === 'expenses' ? <Expenses data={data} reload={reload} /> : <Shares data={data} reload={reload} />}</>
}

function Problems({ list }: { list: string[] }) {
  const { t } = useApp()
  return list.length ? <p className="answer warn" role="alert">{t('costs.problems')} ({list.slice(0, 5).join('; ')}{list.length > 5 && '…'})</p> : null
}

function useDepartments() {
  const { meta, named } = useApp()
  const of = (type: Department['type']) => meta.departments.filter(d => d.type === type)
  return { name: (id: number) => named(meta.departments.find(d => d.id === id)), of, all: meta.departments }
}

function Overhead({ data, reload }: { data: Costs; reload: () => void }) {
  const { t, money, num, date, shortMonth, meta, percent } = useApp()
  const departments = useDepartments()
  const months = [...new Set(data.production.map(p => p.month))].sort()
  const [month, setMonth] = useState('')
  const [rate, setRate] = useState<{ departmentId: number; perHourTry: number; validFrom: string }>()
  const inMonth = (x: { month: string }) => !month || x.month === month
  const thisMonth = meta.today.slice(0, 8) + '01'
  const rows = departments.of('Production').map(d => {
    const own = data.production.filter(p => p.departmentId === d.id && inMonth(p))
    const sum = (of: (p: Production) => number) => total(own, of)
    return { id: d.id, own: sum(p => p.own), shared: sum(p => p.shared), spent: sum(p => p.spent), machine: sum(p => p.machine), overhead: sum(p => p.overhead), notCharged: sum(p => p.notCharged), hours: sum(p => p.hours), paid: sum(p => p.paidHours), idle: sum(p => p.idleWages) }
  })
  const cells = (r: Omit<(typeof rows)[0], 'id'>) => <><td className="n">{money(r.own)}</td><td className="n">{money(r.shared)}</td><td className="n"><b>{money(r.spent)}</b></td><td className="n">{money(r.machine)}</td><td className="n">{money(r.overhead)}</td><td className="n"><b>{money(r.notCharged)}</b></td><td className="n">{money(r.idle)}</td>
    <td className="n">{num(r.hours, 1)} / {num(r.paid, 0)}{r.paid > 0 && <small>{percent(r.hours / r.paid)}</small>}</td></>
  const add = (of: (r: (typeof rows)[0]) => number) => total(rows, of)
  const notShared = data.notShared.filter(inMonth)
  return (
    <>
      <h2>{t('costs.rates')}</h2>
      <p className="muted">{t('costs.ratesHint')}</p>
      <Table head={[t('department'), '#' + t('costs.rateNow'), '#' + t('costs.suggested'), '#' + t('costs.whenFull'), '']}>
        {departments.of('Production').map(d => {
          const own = data.rates.filter(r => r.departmentId === d.id)
          const now = own.find(r => r.validFrom <= meta.today && (!r.validTo || r.validTo > meta.today))
          const next = own.find(r => r.validFrom > meta.today)
          const s = data.suggested.find(x => x.departmentId === d.id)
          return <tr key={d.id}><td><b>{departments.name(d.id)}</b></td>
            <td className="n">{now ? <>{num(now.perHourTry)}<small>{t('costs.approved', { d: date(now.validFrom), n: now.approvedBy })}</small></> : <span className="muted">{t('costs.pctInstead', { n: num(data.companyPct) })}</span>}{next && <small>{t('costs.next', { d: date(next.validFrom), n: num(next.perHourTry) })}</small>}</td>
            <td className="n">{s?.perHourTry == null ? '–' : num(s.perHourTry)}<small>{t('costs.atHours', { n: num(s?.hours ?? 0, 0) })}</small></td><td className="n">{s?.whenFull == null ? '–' : num(s.whenFull)}<small>{t('costs.atHours', { n: num(s?.fullHours ?? 0, 0) })}</small></td>
            <td className="n"><button onClick={() => setRate({ departmentId: d.id, perHourTry: now?.perHourTry ?? s?.whenFull ?? 0, validFrom: next?.validFrom ?? (now && now.validFrom > thisMonth ? meta.today : thisMonth) })}>{t('costs.setRate')}</button></td></tr>
        })}
      </Table>

      <div className="title"><h2>{t('costs.balance')}</h2><Field label={t('field.Month')}><select value={month} onChange={e => setMonth(e.target.value)}><option value="">{t('all')}</option>{months.map(m => <option key={m} value={m}>{shortMonth(m)}</option>)}</select></Field></div>
      <p className="muted">{t('costs.balanceHint')}</p>
      <Table head={[t('department'), '#' + t('costs.own'), '#' + t('costs.shared'), '#' + t('costs.spent'), '#' + t('costs.chargedMachine'), '#' + t('costs.chargedOverhead'), '#' + t('costs.notCharged'), '#' + t('costs.idle'), '#' + t('costs.hours')]}>
        {[...rows.map(r => <tr key={r.id}><td>{departments.name(r.id)}</td>{cells(r)}</tr>),
          <tr key="sum" className="sum"><td>{t('total')} (TRY)</td>{cells({ own: add(r => r.own), shared: add(r => r.shared), spent: add(r => r.spent), machine: add(r => r.machine), overhead: add(r => r.overhead), notCharged: add(r => r.notCharged), hours: add(r => r.hours), paid: add(r => r.paid), idle: add(r => r.idle) })}</tr>]}
      </Table>
      {notShared.length > 0 && <p className="answer warn">{t('costs.notShared', { n: money(total(notShared, x => x.amountTry)), d: [...new Set(notShared.map(x => departments.name(x.departmentId)))].join(', ') })} <a href="#/costs/shares">{t('costs.shares')}</a></p>}

      <h2>{t('costs.byDepartment')}</h2>
      <p className="muted">{t('costs.byDepartmentHint')}</p>
      <Table head={[t('department'), t('department.type'), '#' + t('costs.booked'), '#' + t('costs.wages'), '#' + t('costs.spareParts'), '#' + t('total')]}>
        {departments.all.map(d => {
          const own = data.departments.filter(x => x.departmentId === d.id && inMonth(x))
          return <tr key={d.id}><td>{departments.name(d.id)}</td><td>{t(`department.type.${d.type}`)}</td><td className="n">{money(total(own, x => x.booked))}</td><td className="n">{d.type === 'Production' ? <span className="muted">{t('costs.inHours')}</span> : money(total(own, x => x.wages))}</td><td className="n">{money(total(own, x => x.parts))}</td><td className="n"><b>{money(total(own, x => x.total))}</b></td></tr>
        })}
      </Table>
      {rate && <RecordForm title={`${t('costs.setRate')}: ${departments.name(rate.departmentId)}`} start={rate} submit={t('costs.approve')} onClose={() => setRate(undefined)} onDone={() => { setRate(undefined); reload() }} save={v => call('POST', '/costs/rates', v)}
        fields={[{ key: 'perHourTry', label: t('costs.perHour'), type: 'number' }, { key: 'validFrom', label: t('items.validFrom'), type: 'date', hint: t('costs.rateFromHint') }]} />}
    </>
  )
}

function Expenses({ data, reload }: { data: Costs; reload: () => void }) {
  const { t, num, date, dynamic, meta } = useApp()
  const departments = useDepartments()
  const [bill, setBill] = useState<Bill & { lines: Line[] }>()
  const [expense, setExpense] = useState<Expense>()
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<Expense>()
  const action = useAction()
  const done = () => { setBill(undefined); setExpense(undefined); setAdding(false); setRemoving(undefined); reload() }
  const put = (b: Bill, body: { lines: Line[]; notExpense: boolean }) => action.run(async () => { await call('PUT', `/costs/bills/${b.id}`, body); reload() })
  const parts = (lines: Line[]) => lines.map((l, i) => <small key={i}>{departments.name(l.departmentId)} · {dynamic('costs.kind.' + l.kind)}: {num(l.amount)}</small>)
  const which = (b: Bill) => <><td>{date(b.date)}</td><td><b>{b.party}</b><small>{b.number}{b.note && ` · ${b.note}`}</small></td><td className="n">{num(b.net)} {b.currency}</td></>
  const billHead = [t('date'), t('entity.Bill'), '#' + t('costs.net')]
  return (
    <>
      <h2>{t('costs.toBook')}</h2>
      <p className="muted">{t('costs.toBookHint')}</p>
      {action.problem}
      <Table head={[...billHead, '']}>
        {data.toBook.map(b => <tr key={b.id}>{which(b)}<td className="n buttons"><button disabled={action.busy} onClick={() => put(b, { lines: [], notExpense: true })}>{t('costs.notExpense')}</button><button className="primary" onClick={() => setBill({ ...b, lines: b.suggested })}>{t('costs.book')}</button></td></tr>)}
      </Table>
      <div className="title"><h2>{t('costs.others')}</h2><button className="primary" onClick={() => setAdding(true)}>{t('costs.newExpense')}</button></div>
      <p className="muted">{t('costs.othersHint')}</p>
      <Table head={[t('date'), t('field.Note'), t('department'), t('costs.kind'), '#' + t('costs.amountTry'), '']}>
        {data.expenses.map(x => <tr key={x.id}><td>{date(x.date)}</td><td>{x.note}<small>{x.createdBy}</small></td><td>{departments.name(x.departmentId)}</td><td>{dynamic('costs.kind.' + x.kind)}</td><td className="n">{num(x.amount)}</td>
          <td className="n buttons"><button onClick={() => setExpense(x)}>{t('edit')}</button><button onClick={() => setRemoving(x)}>{t('delete')}</button></td></tr>)}
      </Table>
      <h2>{t('costs.bookedBills')}</h2>
      <Table head={[...billHead, t('costs.departments'), '']}>
        {data.booked.map(b => <tr key={b.id}>{which(b)}<td>{b.notExpense ? <span className="muted">{t('costs.notExpense')}</span> : parts(b.lines)}</td>
          <td className="n buttons">{b.notExpense ? <button disabled={action.busy} onClick={() => put(b, { lines: [], notExpense: false })}>{t('costs.undo')}</button> : <button onClick={() => setBill(b)}>{t('edit')}</button>}</td></tr>)}
      </Table>
      {bill && <SplitForm title={`${bill.party}: ${bill.number}`} net={bill.net} currency={bill.currency} start={bill.lines} onClose={() => setBill(undefined)} save={async lines => { await call('PUT', `/costs/bills/${bill.id}`, { lines, notExpense: false }); done() }} />}
      {adding && <NewExpense onClose={() => setAdding(false)} onDone={done} />}
      {expense && <RecordForm title={t('costs.expense')} start={expense} onClose={() => setExpense(undefined)} onDone={done} save={v => call('PUT', `/costs/expenses/${v.id}`, v)}
        fields={[{ key: 'date', label: t('date'), type: 'date', max: meta.today }, { key: 'note', label: t('field.Note') }, { key: 'departmentId', label: t('department'), options: departments.all.map(d => [d.id, departments.name(d.id)]) }, { key: 'kind', label: t('costs.kind'), options: kinds.map(k => [k, dynamic('costs.kind.' + k)]) }, { key: 'amount', label: t('costs.amountTry'), type: 'number', step: 0.01, min: 0.01 }]} />}
      {removing && <Confirm title={`${t('delete')}: ${removing.note}`} text={t('costs.deleteHint', { n: num(removing.amount), d: departments.name(removing.departmentId) })} submit={t('delete')} run={() => call('DELETE', `/costs/expenses/${removing.id}`)} onClose={() => setRemoving(undefined)} onDone={done} />}
    </>
  )
}

/** Divides an amount between departments, as rows of department, kind and amount. */
function Lines({ lines, set, rest }: { lines: Line[]; set: (l: Line[]) => void; rest?: number }) {
  const { t, dynamic } = useApp()
  const departments = useDepartments()
  const change = (i: number, x: Partial<Line>) => set(lines.map((l, n) => (n === i ? { ...l, ...x } : l)))
  return (
    <div className="full">
      <Table head={[t('department'), t('costs.kind'), '#' + t('field.Amount'), '']}>
        {lines.map((l, i) => <tr key={i} className="entry">
          <td><select aria-label={t('department')} required value={l.departmentId || ''} onChange={e => change(i, { departmentId: Number(e.target.value) })}><option value="" />
            {(['Production', 'Support', 'Management'] as const).map(type => <optgroup key={type} label={t(`department.type.${type}`)}>{departments.of(type).map(d => <option key={d.id} value={d.id}>{departments.name(d.id)}</option>)}</optgroup>)}</select></td>
          <td><select aria-label={t('costs.kind')} value={l.kind} onChange={e => change(i, { kind: e.target.value })}>{kinds.map(k => <option key={k} value={k}>{dynamic('costs.kind.' + k)}</option>)}</select></td>
          <td className="n"><NumberInput label={t('field.Amount')} step={0.01} min={0.01} value={l.amount} onChange={amount => change(i, { amount })} /></td>
          <td>{lines.length > 1 && <button type="button" onClick={() => set(lines.filter((_, n) => n !== i))}>{t('remove')}</button>}</td></tr>)}
      </Table>
      <div className="spaced"><button type="button" onClick={() => set([...lines, { departmentId: 0, kind: lines.at(-1)?.kind ?? 'Other', amount: Math.max(0, rest ?? 0) }])}>{t('costs.addDepartment')}</button></div>
    </div>
  )
}

function SplitForm({ title, net, currency, start, save, onClose }: { title: string; net: number; currency: string; start: Line[]; save: (lines: Line[]) => Promise<unknown>; onClose: () => void }) {
  const { t, num } = useApp()
  const [lines, set] = useState<Line[]>(start.length ? start : [{ departmentId: 0, kind: 'Other', amount: net }])
  const rest = cents(net - total(lines, l => l.amount))
  return (
    <Dialog title={title} onClose={onClose} wide>
      <p>{t('costs.net')}: <b>{num(net)} {currency}</b></p>
      <Form submit={t('save')} onSubmit={() => save(lines)}><Lines lines={lines} set={set} rest={rest} />
        {rest !== 0 && <p className="full problem">{t(rest > 0 ? 'costs.left' : 'costs.tooMuch', { n: num(Math.abs(rest)), c: currency })}</p>}</Form>
    </Dialog>
  )
}

function NewExpense({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const { t, num, meta } = useApp()
  const [date, setDate] = useState(meta.today)
  const [note, setNote] = useState('')
  const [lines, setLines] = useState<Line[]>([{ departmentId: 0, kind: 'Other', amount: 0 }])
  return (
    <Dialog title={t('costs.newExpense')} onClose={onClose} wide>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', '/costs/expenses', { date, note, lines }); onDone() }}>
        <Field label={t('date')}><input type="date" required max={meta.today} value={date} onChange={e => setDate(e.target.value)} /></Field>
        <Field label={t('field.Note')} hint={t('costs.noteHint')}><input required value={note} onChange={e => setNote(e.target.value)} /></Field>
        <Lines lines={lines} set={setLines} />
        <p className="full">{t('total')}: <b>{num(total(lines, l => l.amount))} TRY</b> <span className="muted">{t('costs.withoutVat')}</span></p>
      </Form>
    </Dialog>
  )
}

function Shares({ data, reload }: { data: Costs; reload: () => void }) {
  const { t, num, date, meta } = useApp()
  const departments = useDepartments()
  const [editing, setEditing] = useState<{ id: number; from: string; pct: Record<number, number> }>()
  const thisMonth = meta.today.slice(0, 7)
  const text = (list: Share[]) => list.map(s => `${departments.name(s.toDepartmentId)} %${num(s.pct)}`).join(', ')
  return (
    <>
      <p className="muted">{t('costs.sharesHint')}</p>
      <Table head={[t('department'), t('costs.sharedTo'), t('items.validFrom'), '']}>
        {departments.of('Support').map(d => {
          const own = data.shares.filter(s => s.fromDepartmentId === d.id)
          const now = own.filter(s => s.validFrom <= meta.today && (!s.validTo || s.validTo > meta.today))
          const next = own.filter(s => s.validFrom > meta.today)
          return <tr key={d.id}><td><b>{departments.name(d.id)}</b></td><td>{now.length ? text(now) : <span className="muted">{t('costs.noShare')}</span>}{next.length > 0 && <small>{t('costs.next', { d: date(next[0].validFrom), n: text(next) })}</small>}</td><td>{now.length > 0 && date(now[0].validFrom)}</td>
            <td className="n"><button onClick={() => setEditing({ id: d.id, from: (next[0]?.validFrom ?? thisMonth).slice(0, 7), pct: Object.fromEntries((next.length ? next : now).map(s => [s.toDepartmentId, s.pct])) })}>{t('edit')}</button></td></tr>
        })}
      </Table>
      {editing && <ShareForm start={editing} onClose={() => setEditing(undefined)} onDone={() => { setEditing(undefined); reload() }} />}
    </>
  )
}

function ShareForm({ start, onClose, onDone }: { start: { id: number; from: string; pct: Record<number, number> }; onClose: () => void; onDone: () => void }) {
  const { t, num } = useApp()
  const departments = useDepartments()
  const [from, setFrom] = useState(start.from)
  const [pct, setPct] = useState(start.pct)
  const sum = cents(total(Object.values(pct), x => x))
  return (
    <Dialog title={departments.name(start.id)} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('PUT', `/costs/shares/${start.id}`, { validFrom: from + '-01', shares: Object.entries(pct).filter(([, p]) => p > 0).map(([id, p]) => ({ toDepartmentId: Number(id), pct: p })) }); onDone() }}>
        {departments.of('Production').map(d => <Field key={d.id} label={`${departments.name(d.id)} %`}><NumberInput value={pct[d.id] ?? 0} max={100} step={0.01} onChange={n => setPct({ ...pct, [d.id]: n })} /></Field>)}
        <Field label={t('costs.fromMonth')}><input type="month" required value={from} onChange={e => setFrom(e.target.value)} /></Field>
        <p className={'full' + (sum === 100 || sum === 0 ? ' muted' : ' problem')}>{t('total')}: %{num(sum)}{sum === 0 && ` · ${t('costs.noShare')}`}</p>
      </Form>
    </Dialog>
  )
}
