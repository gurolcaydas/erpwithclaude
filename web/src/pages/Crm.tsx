import { useState } from 'react'
import { call, useData } from '../api'
import { languages, useApp, type Text } from '../app'
import type { Contact, CrmActivity, CrmCustomer, CrmState, Ticket, TicketStatus } from '../types'
import { addDays, Confirm, Dialog, Field, Fields, Form, ItemName, Loading, RecordForm, Table, useAction, useHash } from '../ui'
import { NewReturn } from './Quality'

const tabs: { key: string; label: Text }[] = [{ key: 'tickets', label: 'crm.tickets' }, { key: 'tasks', label: 'crm.tasks' }, { key: 'customers', label: 'records.customers' }]
/** Days to solve a ticket, as a starting point for the date. */
const solveWithin = { High: 2, Normal: 7, Low: 14 }
type Person = CrmState['people'][0]
type TicketDraft = { id?: number; customerId: number } & Pick<Ticket, 'contactId' | 'kind' | 'priority' | 'subject' | 'description' | 'assigneeId' | 'dueOn' | 'orderId' | 'returnId'> & { lotNumber: string }

export function CrmPage() {
  const { t, num } = useApp()
  const [, tab, id] = useHash()
  const { data, error, reload } = useData<CrmState>('/crm')
  if (!data) return <Loading error={error} />
  if (tab === 'customers' && id) return <CustomerCard key={id} id={Number(id)} people={data.people} onChange={reload} />
  const current = tabs.find(x => x.key === tab) ?? tabs[0]
  const open = data.tickets.filter(x => x.status !== 'Closed')
  return (
    <>
      <div className="title"><h1>{t('nav.crm')}</h1></div>
      <dl className="tiles">
        <div><dt>{t('crm.openTickets')}</dt><dd>{num(open.length)}</dd><small>{t('crm.waitingCount', { n: open.filter(x => x.status === 'Waiting').length })}</small></div>
        <div><dt>{t('crm.toDo')}</dt><dd>{num(data.tasks.length)}</dd></div>
        <div><dt>{t('crm.complaints')}</dt><dd>{num(data.year.complaints)}</dd></div>
        {data.year.days !== null && <div><dt>{t('crm.solveDays')}</dt><dd>{num(data.year.days, 1)} {t('days')}</dd></div>}
      </dl>
      <div className="tabs" role="group" aria-label={t('nav.crm')}>{tabs.map(x => <button key={x.key} aria-pressed={x === current} onClick={() => { location.hash = `#/crm/${x.key}` }}>{t(x.label)}</button>)}</div>
      {current.key === 'tickets' && <Tickets list={data.tickets} people={data.people} openId={Number(id ?? 0)} onChange={reload} />}
      {current.key === 'tasks' && <Tasks list={data.tasks} people={data.people} onChange={reload} />}
      {current.key === 'customers' && <CustomerList list={data.customers} tickets={data.tickets} tasks={data.tasks} />}
    </>
  )
}

function CustomerList({ list, tickets, tasks }: { list: CrmCustomer[]; tickets: Ticket[]; tasks: CrmActivity[] }) {
  const { t, date, num, meta } = useApp()
  const [search, setSearch] = useState('')
  const find = search.toLocaleLowerCase('tr')
  return (
    <>
      <input className="search spaced" type="search" aria-label={t('crm.search')} placeholder={t('crm.search')} value={search} onChange={e => setSearch(e.target.value)} />
      <Table head={[t('customer'), t('crm.contact'), t('crm.lastContact'), t('crm.nextTask'), '#' + t('crm.openOrders'), '#' + t('crm.openTickets')]}>
        {list.filter(c => `${c.name} ${c.code} ${c.city} ${c.contact ?? ''}`.toLocaleLowerCase('tr').includes(find)).map(c => {
          const next = tasks.filter(x => x.customerId === c.id).sort((a, b) => a.dueOn!.localeCompare(b.dueOn!))[0]
          return (
            <tr key={c.id}><td><a href={`#/crm/customers/${c.id}`}><b>{c.name}</b></a><small>{[c.code, c.city, c.country].filter(Boolean).join(' · ')}</small>{!c.active && <span className="tag warn">{t('inactive')}</span>}</td><td>{c.contact}</td>
              <td>{c.lastContact && date(c.lastContact)}</td><td>{next && <><span className={next.dueOn! < meta.today ? 'late' : ''}>{date(next.dueOn!)}</span><small>{next.text}</small></>}</td>
              <td className="n">{num(c.openOrders)}</td><td className="n">{num(tickets.filter(x => x.customerId === c.id && x.status !== 'Closed').length)}</td></tr>)
        })}
      </Table>
    </>
  )
}

const people = (list: Person[]): [number | null, string][] => [[null, '–'], ...list.map(p => [p.id, p.name] as [number, string])]

function Tasks({ list, people: staff, onChange, customerId }: { list: CrmActivity[]; people: Person[]; onChange: () => void; customerId?: number }) {
  const { t, date, meta, me } = useApp()
  const [open, setOpen] = useState<{ id?: number; customerId: number; text: string; dueOn: string; assigneeId: number | null }>()
  const [who, setWho] = useState<number | null>(null)
  const action = useAction()
  const mine = list.filter(x => !who || x.assigneeId === who).sort((a, b) => a.dueOn!.localeCompare(b.dueOn!))
  return (
    <>
      <div className="title"><h2>{t('crm.tasks')}</h2><span className="inline">
        {!customerId && <Field label={t('crm.assignee')}><select value={who ?? ''} onChange={e => setWho(Number(e.target.value) || null)}><option value="">{t('all')}</option>{staff.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field>}
        <button onClick={() => setOpen({ customerId: customerId ?? 0, text: '', dueOn: addDays(meta.today, 7), assigneeId: staff.find(p => p.id === me.id)?.id ?? null })}>{t('crm.newTask')}</button></span></div>
      {action.problem}
      <Table head={[t('crm.dueOn'), t('crm.task'), ...(customerId ? [] : [t('customer')]), t('crm.assignee'), '']}>
        {mine.map(x => <tr key={x.id}><td className={`nowrap ${x.dueOn! < meta.today ? 'late' : ''}`}>{date(x.dueOn!)}</td><td>{x.text}</td>{!customerId && <td><a href={`#/crm/customers/${x.customerId}`}>{x.customer}</a></td>}<td>{x.assignee}</td>
          <td className="n buttons"><button onClick={() => setOpen({ id: x.id, customerId: x.customerId, text: x.text, dueOn: x.dueOn!, assigneeId: x.assigneeId })}>{t('edit')}</button><button className="primary" disabled={action.busy} onClick={() => action.run(async () => { await call('POST', `/crm/tasks/${x.id}/done`); onChange() })}>{t('crm.done')}</button></td></tr>)}
      </Table>
      {open && <RecordForm title={t(open.id ? 'crm.task' : 'crm.newTask')} start={open} onClose={() => setOpen(undefined)} onDone={() => { setOpen(undefined); onChange() }} save={v => open.id ? call('PUT', `/crm/tasks/${open.id}`, v) : call('POST', '/crm/tasks', v)} fields={[
        { key: 'customerId', label: t('customer'), options: meta.customers.map(c => [c.id, c.name]), when: () => !open.id && !customerId },
        { key: 'text', label: t('crm.task') }, { key: 'dueOn', label: t('crm.dueOn'), type: 'date' }, { key: 'assigneeId', label: t('crm.assignee'), options: people(staff), optional: true }]} />}
    </>
  )
}

const statusTag: Record<TicketStatus, string> = { Open: 'warn', Waiting: '', Closed: 'good' }

function Tickets({ list, people: staff, onChange, customerId, openId }: { list: Ticket[]; people: Person[]; onChange: () => void; customerId?: number; openId?: number }) {
  const { t, date, dynamic, meta, me } = useApp()
  const [closed, setClosed] = useState(false)
  const [filter, setFilter] = useState({ kind: '', assigneeId: 0 })
  const [chosen, setChosen] = useState(openId)
  const [creating, setCreating] = useState(false)
  const shown = list.filter(x => (x.status === 'Closed') === closed && (!filter.kind || x.kind === filter.kind) && (!filter.assigneeId || x.assigneeId === filter.assigneeId))
  if (!closed) shown.sort((a, b) => (a.dueOn ?? '9').localeCompare(b.dueOn ?? '9'))
  const ticket = list.find(x => x.id === chosen)
  return (
    <>
      <div className="title"><h2>{t('crm.tickets')}</h2><button className="primary" onClick={() => setCreating(true)}>{t('crm.newTicket')}</button></div>
      {!customerId && <div className="filters">
        <Field label={t('status')}><select value={String(closed)} onChange={e => setClosed(e.target.value === 'true')}><option value="false">{t('crm.notClosed')}</option><option value="true">{t('crm.status.Closed')}</option></select></Field>
        <Field label={t('crm.kind')}><select value={filter.kind} onChange={e => setFilter({ ...filter, kind: e.target.value })}><option value="">{t('all')}</option>{kinds.map(k => <option key={k} value={k}>{dynamic('crm.kind.' + k)}</option>)}</select></Field>
        <Field label={t('crm.assignee')}><select value={filter.assigneeId} onChange={e => setFilter({ ...filter, assigneeId: Number(e.target.value) })}><option value={0}>{t('all')}</option>{staff.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field></div>}
      <Table head={[t('crm.ticket'), ...(customerId ? [] : [t('customer')]), t('order'), t('crm.assignee'), t(closed ? 'crm.closedOn' : 'crm.solveBy'), t('status')]}>
        {(customerId ? list : shown).map(x => (
          <tr key={x.id}><td><button className="link" onClick={() => setChosen(x.id)}>{x.subject}</button><small>{x.number} · {dynamic('crm.kind.' + x.kind)}</small></td>
            {!customerId && <td><a href={`#/crm/customers/${x.customerId}`}>{x.customer}</a></td>}
            <td>{x.order}<small>{[x.lotNumber, x.return].filter(Boolean).join(' · ')}</small></td><td>{x.assignee}</td>
            <td className={x.status !== 'Closed' && x.dueOn && x.dueOn < meta.today ? 'late' : ''}>{x.closedOn ? date(x.closedOn) : x.dueOn && date(x.dueOn)}</td>
            <td><span className={`tag ${statusTag[x.status]}`}>{dynamic('crm.status.' + x.status)}</span>{x.priority === 'High' && x.status !== 'Closed' && <> <span className="tag bad">{t('crm.priority.High')}</span></>}</td></tr>))}
      </Table>
      {ticket && <TicketDialog key={ticket.id} ticket={ticket} people={staff} onClose={() => { setChosen(undefined); if (openId) location.hash = '#/crm/tickets' }} onChange={onChange} />}
      {creating && <TicketForm people={staff} fixed={!!customerId} onClose={() => setCreating(false)} onDone={() => { setCreating(false); onChange() }}
        start={{ customerId: customerId ?? 0, contactId: null, kind: 'Complaint', priority: 'Normal', subject: '', description: '', assigneeId: staff.find(p => p.id === me.id)?.id ?? null, dueOn: addDays(meta.today, solveWithin.Normal), orderId: null, returnId: null, lotNumber: '' }} />}
    </>
  )
}

const kinds = ['Complaint', 'Request', 'Question'] as const

function TicketForm({ start, people: staff, fixed, onClose, onDone }: { start: TicketDraft; people: Person[]; fixed: boolean; onClose: () => void; onDone: () => void }) {
  const { t, dynamic, meta, items, named } = useApp()
  const [v, setValue] = useState(start)
  const set = (x: TicketDraft) => setValue({ ...x, ...(x.customerId !== v.customerId && { contactId: null, orderId: null }), ...(x.priority !== v.priority && !x.id && { dueOn: addDays(meta.today, solveWithin[x.priority]) }) })
  return (
    <Dialog title={t(start.id ? 'crm.ticket' : 'crm.newTicket')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await (start.id ? call('PUT', `/crm/tickets/${start.id}`, v) : call('POST', '/crm/tickets', v)); onDone() }}>
        <Fields value={v} set={set} fields={[
          { key: 'customerId', label: t('customer'), options: meta.customers.map(c => [c.id, c.name]), when: () => !fixed && !start.id },
          { key: 'kind', label: t('crm.kind'), options: kinds.map(k => [k, dynamic('crm.kind.' + k)]) },
          { key: 'priority', label: t('crm.priority'), options: ['High', 'Normal', 'Low'].map(k => [k, dynamic('crm.priority.' + k)]) },
          { key: 'subject', label: t('crm.subject') }, { key: 'description', label: t('crm.description'), type: 'long', optional: true }]} />
        {!!v.customerId && <Related key={v.customerId} v={v} set={set} name={id => named(items.get(id))} />}
        <Fields value={v} set={set} fields={[{ key: 'lotNumber', label: t('crm.lotNumber'), hint: t('crm.lotHint'), optional: true }, { key: 'assigneeId', label: t('crm.assignee'), options: people(staff), optional: true }, { key: 'dueOn', label: t('crm.solveBy'), type: 'date', optional: true }]} />
      </Form>
    </Dialog>
  )
}

/** The people and orders of the chosen customer. */
function Related({ v, set, name }: { v: TicketDraft; set: (v: TicketDraft) => void; name: (item: number) => string }) {
  const { t } = useApp()
  const { data } = useData<CrmCustomerCard>(`/crm/customers/${v.customerId}`)
  if (!data) return null
  return <Fields value={v} set={set} fields={[
    { key: 'contactId', label: t('crm.contact'), options: [[null, '–'], ...data.contacts.filter(c => c.active || c.id === v.contactId).map(c => [c.id, c.name] as [number, string])], optional: true },
    { key: 'orderId', label: t('order'), options: [[null, '–'], ...data.orders.map(o => [o.id, `${o.number} · ${name(o.itemId)}`] as [number, string])], optional: true }]} />
}

function TicketDialog({ ticket: x, people: staff, onClose, onChange }: { ticket: Ticket; people: Person[]; onClose: () => void; onChange: () => void }) {
  const { t, date, dynamic, can, lang } = useApp()
  const [text, setText] = useState('')
  const [mode, setMode] = useState<'edit' | 'close' | 'return'>()
  const action = useAction()
  const back = () => { setMode(undefined); onChange() }
  const draft: TicketDraft = { id: x.id, customerId: x.customerId, contactId: x.contactId, kind: x.kind, priority: x.priority, subject: x.subject, description: x.description, assigneeId: x.assigneeId, dueOn: x.dueOn, orderId: x.orderId, returnId: x.returnId, lotNumber: x.lotNumber ?? '' }
  const status = (s: TicketStatus) => action.run(async () => { await call('POST', `/crm/tickets/${x.id}/status`, { status: s, resolution: '' }); onChange() })
  if (mode === 'edit') return <TicketForm start={draft} people={staff} fixed onClose={() => setMode(undefined)} onDone={back} />
  if (mode === 'return') return <NewReturn orderId={x.orderId!} onClose={() => setMode(undefined)} onDone={async id => { await call('PUT', `/crm/tickets/${x.id}`, { ...draft, returnId: id }); back() }} />
  if (mode === 'close') return <RecordForm title={`${t('crm.close')}: ${x.number}`} start={{ resolution: x.resolution }} submit={t('crm.close')} onClose={() => setMode(undefined)} onDone={back} save={v => call('POST', `/crm/tickets/${x.id}/status`, { status: 'Closed', ...v })} fields={[{ key: 'resolution', label: t('crm.resolution'), type: 'long', hint: t('crm.resolutionHint') }]} />
  return (
    <Dialog wide title={`${x.number}: ${x.subject}`} onClose={onClose}>
      <p><span className={`tag ${statusTag[x.status]}`}>{dynamic('crm.status.' + x.status)}</span> {dynamic('crm.kind.' + x.kind)} · {t('crm.priority')}: {dynamic('crm.priority.' + x.priority)}</p>
      {x.description && <p className="said">{x.description}</p>}
      <dl>
        <div><dt>{t('customer')}</dt><dd><a href={`#/crm/customers/${x.customerId}`}>{x.customer}</a>{x.contact && <small> {x.contact}</small>}</dd></div>
        {x.order && <div><dt>{t('order')}</dt><dd>{x.order}</dd></div>}
        {x.lotId && <div><dt>{t('crm.lotNumber')}</dt><dd><a href={`#/quality/lots/${x.lotId}`}>{x.lotNumber}</a></dd></div>}
        {x.return && <div><dt>{t('returns.return')}</dt><dd><a href="#/quality/returns">{x.return}</a></dd></div>}
        <div><dt>{t('crm.assignee')}</dt><dd>{x.assignee ?? '–'}</dd></div>
        <div><dt>{t(x.closedOn ? 'crm.closedOn' : 'crm.solveBy')}</dt><dd>{x.closedOn ? date(x.closedOn) : x.dueOn ? date(x.dueOn) : '–'}</dd></div>
      </dl>
      {x.itemId && <ItemName id={x.itemId} />}
      {x.status === 'Closed' && <p className="answer good"><b>{t('crm.resolution')}:</b> {x.resolution}</p>}
      <h3>{t('crm.history')}</h3>
      <ul className="talk"><li><small>{date(x.createdOn)} · {x.createdBy}</small>{t('crm.opened')}</li>{x.comments.map(c => <li key={c.id}><small>{new Date(c.at).toLocaleString(languages[lang].locale, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Europe/Istanbul' })} · {c.createdBy}</small>{c.text}</li>)}</ul>
      <Form submit={t('crm.addComment')} onSubmit={async () => { await call('POST', `/crm/tickets/${x.id}/comments`, { text }); setText(''); onChange() }}>
        <Fields value={{ text }} set={v => setText(v.text)} fields={[{ key: 'text', label: t('crm.comment'), type: 'long' }]} />
      </Form>
      {action.problem}
      <div className="actions">{x.status === 'Closed' ? <button disabled={action.busy} onClick={() => status('Open')}>{t('crm.reopen')}</button> : <>
        <button onClick={() => setMode('edit')}>{t('edit')}</button>
        {x.orderId && !x.returnId && can('ReceiveReturns') && <button onClick={() => setMode('return')}>{t('returns.new')}</button>}
        <button disabled={action.busy} onClick={() => status(x.status === 'Open' ? 'Waiting' : 'Open')}>{t(x.status === 'Open' ? 'crm.setWaiting' : 'crm.setOpen')}</button>
        <button className="primary" onClick={() => setMode('close')}>{t('crm.close')}</button></>}</div>
    </Dialog>
  )
}

interface CrmCustomerCard {
  customer: { id: number; code: string; name: string; city: string; country: string; email: string; taxNumber: string; currency: string; paymentDays: number }
  owed: { currency: string; open: number; late: number }[] | null; contacts: Contact[]; activities: CrmActivity[]; tickets: Ticket[]
  orders: { id: number; number: string; itemId: number; quantity: number; orderDate: string; promisedDate: string; deliveredOn: string | null; cancelledOn: string | null; currency: string; value: number | null }[]
  quotes: { id: number; number: string; status: string; date: string; validUntil: string; currency: string; value: number | null }[]
  returns: { id: number; number: string; order: string; itemId: number; quantity: number; reason: string; date: string }[]
}

function CustomerCard({ id, people: staff, onChange }: { id: number; people: Person[]; onChange: () => void }) {
  const { t, date, num, price, money, dynamic, can, meta, me } = useApp()
  const { data, error, reload } = useData<CrmCustomerCard>(`/crm/customers/${id}`)
  const [contact, setContact] = useState<Omit<Contact, 'id'> & { id?: number }>()
  const [removing, setRemoving] = useState<Contact>()
  const [talk, setTalk] = useState(false)
  if (!data) return <Loading error={error} />
  const c = data.customer
  const changed = () => { reload(); onChange() }
  const close = () => { setContact(undefined); setRemoving(undefined); setTalk(false) }
  const done = () => { close(); changed() }
  const said = data.activities.filter(a => a.kind !== 'Task' || a.doneOn).sort((a, b) => (b.doneOn ?? b.date).localeCompare(a.doneOn ?? a.date))
  const prices = can('ViewCosts')
  return (
    <>
      <p><a href="#/crm/customers">← {t('records.customers')}</a></p>
      <div className="title"><h1>{c.name}</h1><button className="primary" onClick={() => setTalk(true)}>{t('crm.addNote')}</button></div>
      <p className="muted">{[c.code, c.city, c.country, c.email].filter(Boolean).join(' · ')}</p>
      <dl className="tiles">
        <div><dt>{t('crm.openOrders')}</dt><dd>{num(data.orders.filter(o => !o.deliveredOn && !o.cancelledOn).length)}</dd></div>
        <div><dt>{t('crm.openTickets')}</dt><dd>{num(data.tickets.filter(x => x.status !== 'Closed').length)}</dd></div>
        <div><dt>{t('crm.returned')}</dt><dd>{num(data.returns.length)}</dd></div>
        {data.owed?.map(o => <div key={o.currency}><dt>{t('crm.owes')}</dt><dd>{money(o.open)} {o.currency}</dd>{o.late > 0 && <small className="late">{t('crm.owesLate', { n: `${money(o.late)} ${o.currency}` })}</small>}</div>)}
      </dl>
      <Tickets list={data.tickets} people={staff} customerId={id} onChange={changed} />
      <Tasks list={data.activities.filter(a => a.kind === 'Task' && !a.doneOn)} people={staff} customerId={id} onChange={changed} />
      <div className="two plain gap">
        <section>
          <div className="title"><h2 className="first">{t('crm.contacts')}</h2><button onClick={() => setContact({ customerId: id, name: '', title: '', email: '', phone: '', note: '', active: true })}>{t('crm.newContact')}</button></div>
          <Table head={[t('name'), t('crm.reach'), '']}>
            {data.contacts.map(x => <tr key={x.id}><td><b>{x.name}</b><small>{x.title}</small>{!x.active && <span className="tag warn">{t('inactive')}</span>}</td><td>{x.phone && <a href={`tel:${x.phone.replace(/\s/g, '')}`}>{x.phone}</a>}{x.email && <small><a href={`mailto:${x.email}`}>{x.email}</a></small>}{x.note && <small>{x.note}</small>}</td>
              <td className="n buttons"><button onClick={() => setContact(x)}>{t('edit')}</button><button onClick={() => setRemoving(x)}>{t('delete')}</button></td></tr>)}
          </Table>
        </section>
        <section>
          <h2 className="first">{t('crm.history')}</h2>
          {said.length === 0 ? <p className="muted">{t('none')}</p> : <ul className="talk">{said.map(a => <li key={a.id}><small>{date(a.doneOn ?? a.date)} · {dynamic('crm.activity.' + a.kind)} · {[a.contact, a.doneOn ? a.doneBy : a.createdBy].filter(Boolean).join(' · ')}</small>{a.text}</li>)}</ul>}
        </section>
      </div>
      <h2>{t('nav.orders')}</h2>
      <Table head={[t('order'), t('product'), '#' + t('quantity'), t('status'), ...(prices ? ['#' + t('orders.revenue')] : [])]}>
        {data.orders.map(o => <tr key={o.id}><td><b>{o.number}</b><small>{date(o.orderDate)}</small></td><td><ItemName id={o.itemId} /></td><td className="n">{num(o.quantity)}</td>
          <td>{o.cancelledOn ? <span className="tag">{t('orders.cancelled')}</span> : o.deliveredOn ? <><span className="tag good">{t('orders.shipped')}</span><small>{date(o.deliveredOn)}</small></> : <><span className="tag warn">{t('crm.inWork')}</span><small className={o.promisedDate < meta.today ? 'late' : ''}>{t('orders.promised')}: {date(o.promisedDate)}</small></>}</td>
          {prices && <td className="n">{price(o.value!)} {o.currency}</td>}</tr>)}
      </Table>
      {data.quotes.length > 0 && <><h2>{t('nav.quotes')}</h2><Table head={[t('quotes.quote'), t('quotes.validUntil'), t('status'), ...(prices ? ['#' + t('orders.revenue')] : [])]}>
        {data.quotes.map(q => <tr key={q.id}><td><b>{q.number}</b><small>{date(q.date)}</small></td><td>{date(q.validUntil)}</td><td>{dynamic('quotes.' + q.status)}</td>{prices && <td className="n">{price(q.value!)} {q.currency}</td>}</tr>)}</Table></>}
      {data.returns.length > 0 && <><h2>{t('returns.title')}</h2><Table head={[t('returns.return'), t('product'), '#' + t('quantity'), t('supply.reason')]}>
        {data.returns.map(r => <tr key={r.id}><td><b>{r.number}</b><small>{date(r.date)} · {r.order}</small></td><td><ItemName id={r.itemId} /></td><td className="n">{num(r.quantity)}</td><td>{r.reason}</td></tr>)}</Table></>}
      {contact && <RecordForm title={contact.id ? contact.name : t('crm.newContact')} start={contact} onClose={close} onDone={done} save={v => contact.id ? call('PUT', `/crm/contacts/${contact.id}`, v) : call('POST', '/crm/contacts', v)} fields={[
        { key: 'name', label: t('name') }, { key: 'title', label: t('crm.jobTitle'), optional: true }, { key: 'phone', label: t('crm.phone'), optional: true }, { key: 'email', label: t('email'), type: 'email', optional: true }, { key: 'note', label: t('money.note'), optional: true }, { key: 'active', label: t('active'), type: 'check' }]} />}
      {removing && <Confirm title={`${t('delete')}: ${removing.name}`} text={t('crm.deleteHint')} submit={t('delete')} run={() => call('DELETE', `/crm/contacts/${removing.id}`)} onClose={close} onDone={done} />}
      {talk && <RecordForm title={t('crm.addNote')} start={{ customerId: id, kind: 'Call', contactId: null as number | null, date: meta.today, text: '', followUpText: '', followUpOn: addDays(meta.today, 7), followUpBy: staff.find(p => p.id === me.id)?.id ?? null as number | null }} onClose={close} onDone={done} save={v => call('POST', '/crm/activities', v)} fields={[
        { key: 'kind', label: t('crm.how'), options: ['Call', 'Meeting', 'Email', 'Note'].map(k => [k, dynamic('crm.activity.' + k)]) }, { key: 'contactId', label: t('crm.contact'), options: [[null, '–'], ...data.contacts.filter(x => x.active).map(x => [x.id, x.name] as [number, string])], optional: true },
        { key: 'date', label: t('date'), type: 'date', max: meta.today }, { key: 'text', label: t('crm.what'), type: 'long' }, { key: 'followUpText', label: t('crm.next'), hint: t('crm.nextHint'), optional: true },
        { key: 'followUpOn', label: t('crm.dueOn'), type: 'date', when: v => !!v.followUpText }, { key: 'followUpBy', label: t('crm.assignee'), options: people(staff), optional: true, when: v => !!v.followUpText }]} />}
    </>
  )
}
