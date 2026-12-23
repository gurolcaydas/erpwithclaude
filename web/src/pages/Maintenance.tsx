import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { Impact, Machine, MaintenanceJob, MaintenancePlan, MaintenanceState } from '../types'
import { addDays, Confirm, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, RecordForm, Table, useAction } from '../ui'
import { useLines } from './Jobs'
import { ImpactView } from './Supply'

const soonDays = 30
interface Draft { id?: number; number?: string; machineId: number; planId: number | null; breakdown: boolean; description: string; date: string; hours: number }

export function MaintenancePage() {
  const { t, meta, date, num, money, named, can } = useApp()
  const names = useLines()
  const { data, error, reload } = useData<MaintenanceState>('/maintenance')
  const [draft, setDraft] = useState<Draft>()
  const [finishing, setFinishing] = useState<MaintenanceJob>()
  const [stopping, setStopping] = useState<MaintenanceJob>()
  const [machine, setMachine] = useState<Omit<Machine, 'id'> & { id?: number }>()
  const [plan, setPlan] = useState<Omit<MaintenancePlan, 'id' | 'lastDone' | 'runHours' | 'nextDue'> & { id?: number }>()
  const action = useAction()
  if (!data) return <Loading error={error} />
  const manage = can('ManageMaintenance')
  const machines = new Map(data.machines.map(m => [m.id, m]))
  const open = data.jobs.filter(j => j.status === 'Open').sort((a, b) => a.date.localeCompare(b.date))
  const closed = data.jobs.filter(j => j.status !== 'Open')
  const due = data.plans.filter(p => p.nextDue && p.nextDue <= addDays(meta.today, soonDays) && !open.some(j => j.planId === p.id)).sort((a, b) => a.nextDue!.localeCompare(b.nextDue!))
  const close = () => { setDraft(undefined); setFinishing(undefined); setStopping(undefined); setMachine(undefined); setPlan(undefined) }
  const done = () => { close(); reload() }
  const Where = ({ id }: { id: number }) => <><b>{named(machines.get(id))}</b><small>{machines.get(id)?.code} · {names.line(machines.get(id)?.lineId ?? null)}</small></>
  const interval = (p: MaintenancePlan) => [p.everyDays > 0 && t('maintenance.everyDays', { n: p.everyDays }), p.everyHours > 0 && t('maintenance.everyHours', { n: num(p.everyHours), m: num(p.runHours, 0) })].filter(Boolean).join(', ')
  const arrange = (p: MaintenancePlan) => action.run(async () => setDraft({ machineId: p.machineId, planId: p.id, breakdown: false, description: named(p), hours: p.hours, date: (await call<{ date: string }>('GET', `/maintenance/plans/${p.id}/best-day`)).date }))
  return (
    <>
      <div className="title"><h1>{t('nav.maintenance')}</h1>{manage && <span className="buttons">
        <button onClick={() => setDraft({ machineId: 0, planId: null, breakdown: false, description: '', date: meta.today, hours: 2 })}>{t('maintenance.new')}</button>
        <button className="primary" onClick={() => setDraft({ machineId: 0, planId: null, breakdown: true, description: '', date: meta.today, hours: 4 })}>{t('maintenance.breakdown')}</button></span>}</div>
      <p className="muted">{t('maintenance.hint')}</p>
      <dl className="tiles">
        <div><dt>{t('maintenance.breakdowns')}</dt><dd>{num(data.year.breakdowns)}</dd><small>{num(data.year.breakdownHours, 1)} {t('hours')}</small></div>
        <div><dt>{t('maintenance.plannedHours')}</dt><dd>{num(data.year.plannedHours, 1)} {t('hours')}</dd></div>
        {data.year.costTry !== null && <div><dt>{t('maintenance.cost')}</dt><dd>{money(data.year.costTry)} TRY</dd></div>}
      </dl>
      {action.problem}
      <h2>{t('maintenance.open')}</h2>
      <Table head={[t('maintenance.work'), t('maintenance.machine'), t('date'), '#' + t('maintenance.hours'), '']}>
        {open.map(j => <tr key={j.id}><td><b>{j.number}</b> {j.breakdown && <span className="tag bad">{t('maintenance.isBreakdown')}</span>}<small>{j.description}</small></td><td><Where id={j.machineId} /></td>
          <td className={j.date < meta.today && !j.breakdown ? 'late' : ''}>{date(j.date)}</td><td className="n">{num(j.hours, 1)}</td>
          <td className="n buttons">{manage && <><button onClick={() => setDraft(j)}>{t('edit')}</button><button onClick={() => setStopping(j)}>{t('maintenance.cancel')}</button><button className="primary" onClick={() => setFinishing(j)}>{t('maintenance.finish')}</button></>}</td></tr>)}
      </Table>
      <h2>{t('maintenance.due', { n: soonDays })}</h2>
      <Table head={[t('maintenance.work'), t('maintenance.machine'), t('maintenance.dueOn'), '#' + t('maintenance.hours'), '']}>
        {due.map(p => <tr key={p.id}><td><b>{named(p)}</b><small>{interval(p)}</small></td><td><Where id={p.machineId} /></td><td className={p.nextDue! < meta.today ? 'late' : ''}>{date(p.nextDue!)}</td><td className="n">{num(p.hours, 1)}</td>
          <td className="n">{manage && <button className="primary" disabled={action.busy} onClick={() => arrange(p)}>{t('maintenance.arrange')}</button>}</td></tr>)}
      </Table>
      <div className="title"><h2>{t('maintenance.machines')}</h2>{manage && <button onClick={() => setMachine({ code: '', name: '', nameEn: '', lineId: 0, maker: '', serialNumber: '', active: true })}>{t('maintenance.newMachine')}</button>}</div>
      <Table head={[t('maintenance.machine'), t('factory.line'), t('maintenance.plans'), '']}>
        {data.machines.map(m => <tr key={m.id}><td><b>{named(m)}</b><small>{[m.code, m.maker, m.serialNumber].filter(Boolean).join(' · ')}</small>{!m.active && <span className="tag warn">{t('inactive')}</span>}</td><td>{names.line(m.lineId)}</td>
          <td>{data.plans.filter(p => p.machineId === m.id).map(p => <p key={p.id} className="row"><span className={p.active ? '' : 'muted'}>{named(p)}<small>{interval(p)}{p.lastDone && ` · ${t('maintenance.lastDone', { d: date(p.lastDone) })}`}{p.nextDue && ` · ${t('maintenance.next', { d: date(p.nextDue) })}`}</small></span>{manage && <button onClick={() => setPlan(p)}>{t('edit')}</button>}</p>)}</td>
          <td className="n buttons">{manage && <><button onClick={() => setMachine(m)}>{t('edit')}</button><button onClick={() => setPlan({ machineId: m.id, name: '', nameEn: '', everyDays: 30, everyHours: 0, hours: 2, firstDue: addDays(meta.today, 30), active: true })}>{t('maintenance.addPlan')}</button></>}</td></tr>)}
      </Table>
      <h2>{t('maintenance.history')}</h2>
      <Table head={[t('maintenance.work'), t('maintenance.machine'), t('date'), '#' + t('maintenance.hours'), t('maintenance.parts'), ...(can('ViewCosts') ? ['#' + t('maintenance.costTry')] : [])]}>
        {closed.map(j => <tr key={j.id} className={j.status === 'Cancelled' ? 'muted' : ''}><td><b>{j.number}</b> {j.status === 'Cancelled' ? <span className="tag">{t('orders.cancelled')}</span> : j.breakdown && <span className="tag bad">{t('maintenance.isBreakdown')}</span>}<small>{j.description}{j.note && ` · ${j.note}`}</small></td><td><Where id={j.machineId} /></td>
          <td>{date(j.doneOn ?? j.date)}<small>{j.doneBy}</small></td><td className="n">{num(j.actualHours, 1)}</td><td>{j.parts.map(p => <div key={p.itemId}><ItemName id={p.itemId} /><small>{num(p.quantity)}</small></div>)}</td>{can('ViewCosts') && <td className="n">{j.status === 'Done' && money(j.costTry ?? 0)}</td>}</tr>)}
      </Table>
      {draft && <WorkForm draft={draft} machines={data.machines} onClose={close} onDone={done} />}
      {finishing && <Finish job={finishing} onClose={close} onDone={done} />}
      {stopping && <Confirm title={`${t('maintenance.cancel')}: ${stopping.number}`} text={t('maintenance.cancelHint')} submit={t('maintenance.cancel')} run={() => call('POST', `/maintenance/jobs/${stopping.id}/cancel`)} onClose={close} onDone={done} />}
      {machine && <RecordForm title={machine.id ? named(machine) : t('maintenance.newMachine')} start={machine} onClose={close} onDone={done} save={v => machine.id ? call('PUT', `/maintenance/machines/${machine.id}`, v) : call('POST', '/maintenance/machines', v)} fields={[
        { key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'lineId', label: t('factory.line'), options: [...names.lines.values()].map(l => [l.id, named(l)]), hint: t('maintenance.lineHint') },
        { key: 'maker', label: t('maintenance.maker'), optional: true }, { key: 'serialNumber', label: t('maintenance.serial'), optional: true }, { key: 'active', label: t('active'), type: 'check' }]} />}
      {plan && <RecordForm title={plan.id ? named(plan) : `${t('maintenance.addPlan')}: ${named(machines.get(plan.machineId))}`} start={plan} onClose={close} onDone={done} save={v => plan.id ? call('PUT', `/maintenance/plans/${plan.id}`, v) : call('POST', `/maintenance/machines/${plan.machineId}/plans`, v)} fields={[
        { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'everyDays', label: t('maintenance.days'), type: 'number', step: 1, hint: t('maintenance.daysHint') }, { key: 'everyHours', label: t('maintenance.runHours'), type: 'number', hint: t('maintenance.runHoursHint') },
        { key: 'hours', label: t('maintenance.hours'), type: 'number' }, { key: 'firstDue', label: t('maintenance.firstDue'), type: 'date' }, { key: 'active', label: t('active'), type: 'check' }]} />}
    </>
  )
}

function WorkForm({ draft, machines, onClose, onDone }: { draft: Draft; machines: Machine[]; onClose: () => void; onDone: () => void }) {
  const { t, meta, named } = useApp()
  const [v, setValue] = useState(draft)
  const [impact, setImpact] = useState<Impact>()
  const action = useAction()
  const set = (x: Draft) => { setValue(x); setImpact(undefined) }
  const preview = () => action.run(async () => setImpact(await call<Impact>('POST', '/maintenance/preview', { machineId: v.machineId, jobId: draft.id, planId: v.planId, date: v.date, hours: v.hours })))
  return (
    <Dialog wide title={draft.number ?? t(v.breakdown ? 'maintenance.breakdown' : 'maintenance.new')} onClose={onClose}>
      <Form submit={t('save')} extra={<button type="button" disabled={!v.machineId || !v.date || action.busy} onClick={preview}>{t('supply.preview')}</button>}
        onSubmit={async () => { await (draft.id ? call('PUT', `/maintenance/jobs/${draft.id}`, v) : call('POST', '/maintenance/jobs', v)); onDone() }}>
        <Fields value={v} set={set} fields={[
          { key: 'machineId', label: t('maintenance.machine'), options: machines.filter(m => m.active || m.id === v.machineId).map(m => [m.id, `${m.code} · ${named(m)}`]), when: () => !draft.id && !draft.planId },
          { key: 'description', label: t(v.breakdown ? 'maintenance.whatBroke' : 'maintenance.work') },
          { key: 'date', label: t(v.breakdown ? 'maintenance.since' : 'date'), type: 'date', from: v.breakdown ? undefined : draft.date < meta.today ? draft.date : meta.today, max: v.breakdown ? meta.today : undefined, hint: draft.planId && !draft.id ? t('maintenance.bestDay') : undefined },
          { key: 'hours', label: t('maintenance.hours'), type: 'number', hint: t('maintenance.hoursHint') }]} />
        {action.problem}
        {impact && <div className="full"><ImpactView impact={impact} /></div>}
      </Form>
    </Dialog>
  )
}

function Finish({ job, onClose, onDone }: { job: MaintenanceJob; onClose: () => void; onDone: () => void }) {
  const { t, items, named, num, reloadItems } = useApp()
  const [v, set] = useState({ hours: job.hours, serviceCostTry: 0, note: '' })
  const [parts, setParts] = useState<{ itemId: number; quantity: number }[]>([])
  const change = (i: number, x: Partial<(typeof parts)[0]>) => setParts(parts.map((p, n) => (n === i ? { ...p, ...x } : p)))
  return (
    <Dialog title={`${t('maintenance.finish')}: ${job.number}`} onClose={onClose}>
      <p>{job.description}</p>
      <Form submit={t('maintenance.finish')} onSubmit={async () => { await call('POST', `/maintenance/jobs/${job.id}/finish`, { ...v, parts }); reloadItems(); onDone() }}>
        <Fields value={v} set={set} fields={[{ key: 'hours', label: t('maintenance.actualHours'), type: 'number' }, { key: 'serviceCostTry', label: t('maintenance.service'), type: 'number' }, { key: 'note', label: t('quotes.note'), optional: true }]} />
        <fieldset><legend>{t('maintenance.parts')}</legend>
          {parts.map((p, i) => <div key={i} className="fields spaced"><Field label={t('items.part')}><select required value={p.itemId || ''} onChange={e => change(i, { itemId: Number(e.target.value) })}><option value="" />{[...items.values()].filter(x => x.onHand > 0).map(x => <option key={x.id} value={x.id}>{x.code} · {named(x)} ({num(x.onHand)})</option>)}</select></Field>
            <Field label={t('quantity')}><NumberInput value={p.quantity} onChange={quantity => change(i, { quantity })} /></Field><button type="button" onClick={() => setParts(parts.filter((_, n) => n !== i))}>{t('remove')}</button></div>)}
          <button type="button" onClick={() => setParts([...parts, { itemId: 0, quantity: 1 }])}>{t('items.addPart')}</button></fieldset>
      </Form>
    </Dialog>
  )
}
