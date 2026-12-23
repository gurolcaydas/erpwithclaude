import { useState } from 'react'
import { call, useData } from '../api'
import { useApp, type Text } from '../app'
import type { AccountingState, Balance, Closing, JournalEntry, LedgerAccount, Posting } from '../types'
import { Confirm, Dialog, Field, Fields, Form, Loading, NumberInput, RecordForm, Table, useAction, useHash } from '../ui'

const tabs: { key: string; label: Text }[] = [{ key: 'waiting', label: 'books.waiting' }, { key: 'closing', label: 'books.closing' }, { key: 'reports', label: 'books.reports' }, { key: 'journal', label: 'books.journal' }, { key: 'accounts', label: 'books.accounts' }]
type Props = { data: AccountingState; reload: () => void }

export function AccountingPage() {
  const { t, date, meta } = useApp()
  const [, tab] = useHash()
  const { data, error, reload } = useData<AccountingState>('/accounting')
  const [start, setStart] = useState(false)
  if (!data) return <Loading error={error} />
  const current = tabs.find(x => x.key === tab) ?? tabs[0]
  return (
    <>
      <div className="title"><h1>{t('nav.accounting')}</h1></div>
      <p className="muted">{t('books.hint')}</p>
      {!data.booksStart ? <>
        <p>{t('books.startHint')}</p><button className="primary" onClick={() => setStart(true)}>{t('books.start')}</button>
        {start && <RecordForm title={t('books.start')} start={{ date: meta.today.slice(0, 8) + '01' }} fields={[{ key: 'date', label: t('books.firstDay'), type: 'date', hint: t('books.firstDayHint'), max: meta.today }]} onClose={() => setStart(false)} onDone={() => { setStart(false); reload() }} save={v => call('PUT', '/accounting/start', v)} />}
      </> : <>
        <p className="muted">{t('books.state', { a: date(data.booksStart), b: data.booksClosedUntil ? date(data.booksClosedUntil) : '–' })}</p>
        <div className="tabs" role="group" aria-label={t('nav.accounting')}>{tabs.map(x => <button key={x.key} aria-pressed={x === current} onClick={() => { location.hash = `#/accounting/${x.key}` }}>{t(x.label)}{x.key === 'waiting' && data.proposals.length > 0 && ` (${data.proposals.length})`}</button>)}</div>
        {current.key === 'waiting' && <Waiting data={data} reload={reload} />}
        {current.key === 'closing' && <MonthEnd data={data} reload={reload} />}
        {current.key === 'reports' && <Reports data={data} />}
        {current.key === 'journal' && <Journal data={data} reload={reload} />}
        {current.key === 'accounts' && <Accounts data={data} reload={reload} />}
      </>}
    </>
  )
}

/** The lines of one entry: account, party, debit and credit. */
function Lines({ lines, accounts }: { lines: Posting[]; accounts: Map<string, LedgerAccount> }) {
  const { price, named, meta } = useApp()
  const party = (l: Posting) => (l.customerId ? meta.customers.find(c => c.id === l.customerId)?.name : l.supplierId ? meta.suppliers.find(s => s.id === l.supplierId)?.name : '')
  return (
    <table className="posting"><tbody>{[...lines].sort((a, b) => Number(b.amount > 0) - Number(a.amount > 0)).map((l, i) => (
      <tr key={i} className={l.amount < 0 ? 'credit' : ''}><td><b>{l.account}</b> {named(accounts.get(l.account))}<small>{party(l)}{l.currency !== 'TRY' && l.currencyAmount !== 0 && ` ${price(Math.abs(l.currencyAmount))} ${l.currency}`}</small></td><td className="n">{l.amount > 0 && price(l.amount)}</td><td className="n">{l.amount < 0 && price(-l.amount)}</td></tr>))}</tbody></table>
  )
}

const byCode = (data: AccountingState) => new Map(data.accounts.map(a => [a.code, a]))
/** Entered on the money screen, never by hand. */
const fromMoney = (code: string) => ['120', '320', '340', '159'].includes(code.slice(0, 3))

function Waiting({ data, reload }: Props) {
  const { t, date, dynamic, named } = useApp()
  const action = useAction()
  const accounts = byCode(data)
  const ready = data.proposals.filter(p => !p.problem)
  const post = (sources: string[]) => action.run(async () => { await call('POST', '/accounting/post', { sources }); reload() })
  const choose = (bill: number, accountId: number) => action.run(async () => { await call('PUT', `/accounting/bills/${bill}/account`, { accountId }); reload() })
  return (
    <>
      <div className="title"><h2>{t('books.waiting')}</h2>{ready.length > 0 && <button className="primary" disabled={action.busy} onClick={() => post([])}>{t('books.postAll', { n: ready.length })}</button>}</div>
      <p className="muted">{t('books.waitingHint')}</p>
      {action.problem}
      <Table head={[t('date'), t('money.document'), t('books.entry'), '']} empty={data.proposals.length === 0}>
        {data.proposals.map(p => (
          <tr key={p.source}><td className="nowrap">{date(p.date)}</td><td><b>{dynamic('books.kind.' + p.kind)}</b><small>{p.text}</small>{p.replaces && <span className="tag warn">{t(p.lines.length ? 'books.corrects' : 'books.removes', { n: p.replaces })}</span>}</td>
            <td>{p.problem === 'account_missing' ? null : <Lines lines={p.lines} accounts={accounts} />}
              {p.problem && <p className="late">{dynamic('error.' + p.problem)}</p>}
              {p.billId && (p.problem === 'account_missing' || !p.replaces) && p.kind === 'Bill' && <Field label={t('books.billAccount')}><select disabled={action.busy} value={p.lines.find(l => !fromMoney(l.account) && l.account !== '191')?.account ?? ''} onChange={e => choose(p.billId!, accounts.get(e.target.value)!.id)}><option value="" disabled />
                {data.accounts.filter(a => a.active && !fromMoney(a.code) && '1257'.includes(a.code[0]) && !['191', '190'].includes(a.code)).map(a => <option key={a.id} value={a.code}>{a.code} {named(a)}</option>)}</select></Field>}</td>
            <td className="n">{!p.problem && <button disabled={action.busy} onClick={() => post([p.source])}>{t('books.post')}</button>}</td></tr>))}
      </Table>
    </>
  )
}

function MonthEnd({ data, reload }: Props) {
  const { t, month, dynamic, date } = useApp()
  const closing = useData<Closing>('/accounting/close')
  const [asking, setAsking] = useState<'close' | 'reopen'>()
  if (!closing.data) return <Loading error={closing.error} />
  const c = closing.data
  const name = (day: string) => month(new Date(day + 'T00:00'))
  const done = () => { setAsking(undefined); closing.reload(); reload() }
  return (
    <>
      <div className="title"><h2>{t('books.closeMonth', { m: name(c.month) })}</h2><span className="buttons">{data.booksClosedUntil && <button onClick={() => setAsking('reopen')}>{t('books.reopen', { m: name(data.booksClosedUntil) })}</button>}
        {!c.blocked && <button className="primary" onClick={() => setAsking('close')}>{t('books.close')}</button>}</span></div>
      <p className="muted">{t('books.closeHint')}</p>
      {c.blocked && <p className="answer warn">{dynamic('error.' + c.blocked)}</p>}
      {!c.blocked && (c.noWages || c.unbilled.length > 0 || c.missingCosts.length > 0) && <div className="answer warn"><b>{t('books.check')}</b><ul>
        {c.noWages && <li>{t('books.noWages')}</li>}{c.unbilled.length > 0 && <li>{t('books.unbilled', { n: c.unbilled.join(', ') })}</li>}{c.missingCosts.length > 0 && <li>{t('books.missingCosts', { n: c.missingCosts.join(', ') })}</li>}</ul></div>}
      {!c.blocked && <div className="spaced"><Table head={[t('books.step'), t('books.entry')]}>
        {c.entries.map(e => <tr key={e.kind}><td><b>{dynamic('books.kind.' + e.kind)}</b><small>{dynamic('books.why.' + e.kind)}</small><small>{date(e.date)}</small></td><td><Lines lines={e.lines} accounts={byCode(data)} /></td></tr>)}
      </Table></div>}
      {asking && <Confirm title={t(asking === 'close' ? 'books.closeMonth' : 'books.reopen', { m: name(asking === 'close' ? c.month : data.booksClosedUntil!) })} text={t(asking === 'close' ? 'books.closeAsk' : 'books.reopenAsk')} submit={t(asking === 'close' ? 'books.close' : 'books.reopenDo')} run={() => call('POST', `/accounting/${asking}`)} onClose={() => setAsking(undefined)} onDone={done} />}
    </>
  )
}

function usePeriod(data: AccountingState) {
  const { t, meta } = useApp()
  const [v, set] = useState({ from: data.booksStart!, to: data.booksClosedUntil ?? meta.today })
  const picker = <><Field label={t('books.from')}><input type="date" required value={v.from} max={v.to} onChange={e => e.target.value && set({ ...v, from: e.target.value })} /></Field><Field label={t('books.to')}><input type="date" required value={v.to} min={v.from} onChange={e => e.target.value && set({ ...v, to: e.target.value })} /></Field></>
  return { ...v, query: `from=${v.from}&to=${v.to}`, picker }
}

const reports = ['trial', 'income', 'sheet'] as const
interface Row { account: LedgerAccount; opening: number; debit: number; credit: number; moved: number; closing: number }

function Reports({ data }: { data: AccountingState }) {
  const { t, lang, date } = useApp()
  const [report, setReport] = useState<(typeof reports)[number]>('trial')
  const [account, setAccount] = useState<LedgerAccount>()
  const period = usePeriod(data)
  const { data: balances, error } = useData<Balance[]>(`/accounting/balances?${period.query}`)
  const accounts = new Map(data.accounts.map(a => [a.id, a]))
  const rows: Row[] = (balances ?? []).map(b => ({ ...b, account: accounts.get(b.accountId)!, moved: b.debit - b.credit, closing: b.opening + b.debit - b.credit })).sort((a, b) => a.account.code.localeCompare(b.account.code))
  return (
    <>
      <div className="filters"><Field label={t('books.report')}><select value={report} onChange={e => setReport(e.target.value as typeof report)}>{reports.map(r => <option key={r} value={r}>{t(`books.${r}`)}</option>)}</select></Field>{period.picker}</div>
      {!balances ? <Loading error={error} /> : <>
        <div className="title"><h2>{t(`books.${report}`)}<small>{report === 'sheet' ? date(period.to) : `${date(period.from)} – ${date(period.to)}`}</small></h2><a href={`/api/accounting/balances.csv?${period.query}&lang=${lang}`}>{t('books.excel')}</a></div>
        {(!data.booksClosedUntil || period.to > data.booksClosedUntil) && report !== 'trial' && <p className="answer warn">{t('books.notClosed')}</p>}
        {report === 'trial' ? <Trial rows={rows} onOpen={setAccount} /> : report === 'income' ? <Income rows={rows} onOpen={setAccount} /> : <Sheet rows={rows} onOpen={setAccount} />}</>}
      {account && <AccountCard account={account} opening={rows.find(r => r.account.id === account.id)?.opening ?? 0} query={period.query} onClose={() => setAccount(undefined)} />}
    </>
  )
}

function Name({ a, onOpen }: { a: LedgerAccount; onOpen: (a: LedgerAccount) => void }) {
  const { named } = useApp()
  return <button className="link left" onClick={() => onOpen(a)}>{a.code} {named(a)}</button>
}

type ReportProps = { rows: Row[]; onOpen: (a: LedgerAccount) => void }
const sum = (rows: Row[], pick: (r: Row) => number) => Math.round(rows.reduce((s, r) => s + pick(r), 0) * 100) / 100

function Trial({ rows, onOpen }: ReportProps) {
  const { t, price } = useApp()
  const side = (n: number) => (n > 0 ? price(n) : '')
  return (
    <Table head={[t('books.account'), '#' + t('books.opening'), '#' + t('books.debit'), '#' + t('books.credit'), '#' + t('books.debitBalance'), '#' + t('books.creditBalance')]}>
      {[...rows.map(r => <tr key={r.account.id}><td><Name a={r.account} onOpen={onOpen} /></td><td className="n">{r.opening !== 0 && price(r.opening)}</td><td className="n">{side(r.debit)}</td><td className="n">{side(r.credit)}</td><td className="n">{side(r.closing)}</td><td className="n">{side(-r.closing)}</td></tr>),
        <tr key="sum" className="sum"><td>{t('total')}</td><td className="n">{price(sum(rows, r => r.opening))}</td><td className="n">{price(sum(rows, r => r.debit))}</td><td className="n">{price(sum(rows, r => r.credit))}</td><td className="n">{price(sum(rows, r => Math.max(r.closing, 0)))}</td><td className="n">{price(sum(rows, r => Math.max(-r.closing, 0)))}</td></tr>]}
    </Table>
  )
}

/** The order of the official income statement. A sum adds everything above it. */
const incomeGroups: { groups: string[]; total: Text }[] = [
  { groups: ['60'], total: 'books.grossSales' }, { groups: ['61'], total: 'books.netSales' }, { groups: ['62'], total: 'books.grossProfit' }, { groups: ['63'], total: 'books.operating' },
  { groups: ['64', '65', '66'], total: 'books.ordinary' }, { groups: ['67', '68'], total: 'books.beforeTax' }, { groups: ['69'], total: 'books.net' },
]

function Income({ rows, onOpen }: ReportProps) {
  const { t, price } = useApp()
  let running = 0
  const open = sum(rows.filter(r => r.account.code[0] === '7'), r => r.moved)
  return (
    <>
      <Table head={[t('books.account'), '#TRY']}>
        {incomeGroups.flatMap(g => {
          const own = rows.filter(r => g.groups.includes(r.account.code.slice(0, 2)) && r.moved !== 0)
          running += -sum(own, r => r.moved)
          return [...own.map(r => <tr key={r.account.id}><td><Name a={r.account} onOpen={onOpen} /></td><td className="n">{price(-r.moved)}</td></tr>), <tr key={g.total} className="sum"><td>{t(g.total)}</td><td className={'n' + (running < 0 ? ' late' : '')}>{price(running)}</td></tr>]
        })}
      </Table>
      {open !== 0 && <p className="muted">{t('books.costsOpen', { n: price(open) })}</p>}
    </>
  )
}

function Sheet({ rows, onOpen }: ReportProps) {
  const { t, price } = useApp()
  const result = sum(rows.filter(r => '67'.includes(r.account.code[0])), r => -r.closing)
  const part = (classes: string, sign: number) => rows.filter(r => classes.includes(r.account.code[0]) && Math.abs(r.closing) >= 0.005).map(r => ({ ...r, value: r.closing * sign }))
  const side = (title: Text, groups: { key: string; label: Text }[], sign: number) => {
    const total = sum(rows.filter(r => groups.some(g => g.key === r.account.code[0])), r => r.closing * sign) + (sign < 0 ? result : 0)
    return (
      <section><h3>{t(title)}</h3><Table head={[t('books.account'), '#TRY']}>
        {[...groups.flatMap(g => {
          const own = part(g.key, sign)
          const equity = g.key === '5'
          return [...own.map(r => <tr key={r.account.id}><td><Name a={r.account} onOpen={onOpen} /></td><td className="n">{price(r.value)}</td></tr>), ...(equity ? [<tr key="result"><td>{t('books.result')}</td><td className="n">{price(result)}</td></tr>] : []),
            <tr key={g.key} className="sum"><td>{t(g.label)}</td><td className="n">{price(own.reduce((s, r) => s + r.value, 0) + (equity ? result : 0))}</td></tr>]
        }), <tr key="total" className="sum"><td>{t('total')}</td><td className="n">{price(total)}</td></tr>]}
      </Table></section>)
  }
  return <div className="two plain">{side('books.assets', [{ key: '1', label: 'books.class1' }, { key: '2', label: 'books.class2' }], 1)}{side('books.liabilities', [{ key: '3', label: 'books.class3' }, { key: '4', label: 'books.class4' }, { key: '5', label: 'books.class5' }], -1)}</div>
}

/** Every movement of one account, with the balance after it. */
function AccountCard({ account, opening, query, onClose }: { account: LedgerAccount; opening: number; query: string; onClose: () => void }) {
  const { t, date, price, named, dynamic, meta } = useApp()
  const { data, error } = useData<JournalEntry[]>(`/accounting/entries?${query}`)
  let balance = opening
  return (
    <Dialog wide title={`${account.code} ${named(account)}`} onClose={onClose}>
      {!data ? <Loading error={error} /> : <Table head={[t('date'), t('books.entry'), '#' + t('books.debit'), '#' + t('books.credit'), '#' + t('money.balance')]}>
        {[<tr key="opening"><td colSpan={4}>{t('books.opening')}</td><td className="n">{price(opening)}</td></tr>, ...data.flatMap(e => e.lines.filter(l => l.accountId === account.id).map((l, i) => {
          balance += l.amount
          const party = l.customerId ? meta.customers.find(c => c.id === l.customerId)?.name : meta.suppliers.find(s => s.id === l.supplierId)?.name
          return <tr key={`${e.id}/${i}`}><td className="nowrap">{date(e.date)}</td><td>{dynamic('books.kind.' + e.kind)}<small>{[e.number, e.text, party].filter(Boolean).join(' · ')}</small></td><td className="n">{l.amount > 0 && price(l.amount)}</td><td className="n">{l.amount < 0 && price(-l.amount)}</td><td className="n">{price(balance)}</td></tr>
        }))]}
      </Table>}
    </Dialog>
  )
}

function Journal({ data, reload }: Props) {
  const { t, date, dynamic, lang } = useApp()
  const period = usePeriod(data)
  const entries = useData<JournalEntry[]>(`/accounting/entries?${period.query}`)
  const [typing, setTyping] = useState(false)
  const [reversing, setReversing] = useState<JournalEntry>()
  const accounts = byCode(data)
  const codes = new Map(data.accounts.map(a => [a.id, a.code]))
  const done = () => { setTyping(false); setReversing(undefined); entries.reload(); reload() }
  return (
    <>
      <div className="title"><h2>{t('books.journal')}</h2><span className="buttons"><a href={`/api/accounting/journal.csv?${period.query}&lang=${lang}`}>{t('books.excel')}</a><button className="primary" onClick={() => setTyping(true)}>{t('books.newEntry')}</button></span></div>
      <div className="filters">{period.picker}</div>
      {!entries.data ? <Loading error={entries.error} /> : <Table head={[t('date'), t('books.entry'), `${t('books.account')} · ${t('books.debit')} · ${t('books.credit')}`, '']}>
        {entries.data.map(e => <tr key={e.id}><td className="nowrap">{date(e.date)}{e.documentDate !== e.date && <small>{t('books.documentDate')}: {date(e.documentDate)}</small>}</td><td><b>{dynamic('books.kind.' + e.kind)}</b><small>{e.number} · {e.createdBy}</small><small>{e.text}</small></td>
          <td><Lines lines={e.lines.map(l => ({ ...l, account: codes.get(l.accountId)! }))} accounts={accounts} /></td><td className="n">{e.canReverse && <button onClick={() => setReversing(e)}>{t('books.reverse')}</button>}</td></tr>)}
      </Table>}
      {typing && <NewEntry data={data} onClose={() => setTyping(false)} onDone={done} />}
      {reversing && <Confirm title={`${t('books.reverse')}: ${reversing.number}`} text={t('books.reverseHint')} submit={t('books.reverse')} run={() => call('POST', `/accounting/entries/${reversing.id}/reverse`)} onClose={() => setReversing(undefined)} onDone={done} />}
    </>
  )
}

function NewEntry({ data, onClose, onDone }: { data: AccountingState; onClose: () => void; onDone: () => void }) {
  const { t, meta, named, price } = useApp()
  const empty = { accountId: 0, debit: 0, credit: 0, currency: 'TRY', currencyAmount: 0 }
  const [v, set] = useState({ date: meta.today, text: '' })
  const [lines, setLines] = useState([empty, empty])
  const change = (i: number, x: Partial<typeof empty>) => setLines(lines.map((l, n) => (n === i ? { ...l, ...x } : l)))
  const difference = Math.round(lines.reduce((s, l) => s + l.debit - l.credit, 0) * 100) / 100
  const other = lines.some(l => l.currency !== 'TRY')
  return (
    <Dialog wide title={t('books.newEntry')} onClose={onClose}>
      <p className="muted">{t('books.newEntryHint')}</p>
      <Form submit={t('save')} extra={<button type="button" onClick={() => setLines([...lines, { ...empty, ...(difference < 0 ? { debit: -difference } : { credit: difference }) }])}>{t('books.addLine')}</button>} onSubmit={async () => { await call('POST', '/accounting/entries', { ...v, lines }); onDone() }}>
        <Fields value={v} set={set} fields={[{ key: 'date', label: t('date'), type: 'date', max: meta.today }, { key: 'text', label: t('crm.description') }]} />
        <div className="full"><Table head={[t('books.account'), '#' + t('books.debit'), '#' + t('books.credit'), t('currency'), ...(other ? ['#' + t('books.inCurrency')] : []), '']}>
          {lines.map((l, i) => <tr key={i} className="entry">
            <td><select required aria-label={t('books.account')} value={l.accountId || ''} onChange={e => change(i, { accountId: Number(e.target.value) })}><option value="" />{data.accounts.filter(a => a.active && !fromMoney(a.code)).map(a => <option key={a.id} value={a.id}>{a.code} {named(a)}</option>)}</select></td>
            <td className="n"><NumberInput label={t('books.debit')} step={0.01} value={l.debit} onChange={debit => change(i, { debit, ...(debit > 0 && { credit: 0 }) })} /></td><td className="n"><NumberInput label={t('books.credit')} step={0.01} value={l.credit} onChange={credit => change(i, { credit, ...(credit > 0 && { debit: 0 }) })} /></td>
            <td><select aria-label={t('currency')} value={l.currency} onChange={e => change(i, { currency: e.target.value })}>{['TRY', ...meta.currencies].map(c => <option key={c}>{c}</option>)}</select></td>
            {other && <td className="n">{l.currency !== 'TRY' && <NumberInput label={t('books.inCurrency')} step={0.01} value={l.currencyAmount} onChange={currencyAmount => change(i, { currencyAmount })} />}</td>}
            <td>{lines.length > 2 && <button type="button" onClick={() => setLines(lines.filter((_, n) => n !== i))}>{t('remove')}</button>}</td></tr>)}
        </Table></div>
        <p className={difference === 0 ? 'muted full' : 'problem full'}>{t(difference === 0 ? 'books.balanced' : 'books.difference', { n: price(Math.abs(difference)) })}</p>
      </Form>
    </Dialog>
  )
}

function Accounts({ data, reload }: Props) {
  const { t, named } = useApp()
  const [open, setOpen] = useState<Omit<LedgerAccount, 'id'> & { id?: number }>()
  return (
    <>
      <div className="title"><h2>{t('books.accounts')}</h2><button className="primary" onClick={() => setOpen({ code: '', name: '', nameEn: '', active: true })}>{t('books.newAccount')}</button></div>
      <p className="muted">{t('books.accountsHint')}</p>
      <Table head={[t('code'), t('name'), '']}>
        {data.accounts.map(a => <tr key={a.id}><td><b>{a.code}</b></td><td>{named(a)} {!a.active && <span className="tag warn">{t('inactive')}</span>}</td><td className="n"><button onClick={() => setOpen(a)}>{t('edit')}</button></td></tr>)}
      </Table>
      {open && <RecordForm title={open.id ? open.code : t('books.newAccount')} start={open} onClose={() => setOpen(undefined)} onDone={() => { setOpen(undefined); reload() }} save={v => open.id ? call('PUT', `/accounting/accounts/${open.id}`, v) : call('POST', '/accounting/accounts', v)} fields={[
        { key: 'code', label: t('code'), hint: t('books.codeHint'), when: () => !open.id }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'active', label: t('active'), type: 'check' }]} />}
    </>
  )
}
