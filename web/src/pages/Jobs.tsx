import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { Job, JobCostSide, PlannedJob, PlanResponse } from '../types'
import { Dialog, Field, Form, ItemName, Loading, NumberInput, Table, useAction } from '../ui'
import { pegText } from './Supply'

export function JobsPage() {
  const { t, date, num, can, meta, named, items, lang, reloadItems } = useApp()
  const plan = useData<PlanResponse>('/plan')
  const jobs = useData<Job[]>('/jobs')
  const [department, setDepartment] = useState(0)
  const [timing, setTiming] = useState<Job>()
  const [finishing, setFinishing] = useState<Job>()
  const [costing, setCosting] = useState<Job>()
  const action = useAction()
  if (!plan.data || !jobs.data) return <Loading error={plan.error ?? jobs.error} />
  const inDepartment = (itemId: number) => !department || items.get(itemId)?.departmentId === department
  const planned = new Map(plan.data.plan.jobs.filter(j => j.openJobId).map(j => [j.openJobId, j]))
  const refresh = () => { plan.reload(); jobs.reload(); reloadItems(); setTiming(undefined); setFinishing(undefined) }
  const release = (j: PlannedJob) => action.run(async () => {
    await call('POST', '/jobs', { itemId: j.itemId, quantity: j.quantity, start: j.start, madeFor: pegText(j.pegs.filter(p => p.orderNumber), '') })
    refresh()
  })
  const departmentOf = (itemId: number) => named(meta.departments.find(d => d.id === items.get(itemId)?.departmentId))
  const proposed = plan.data.plan.jobs.filter(j => !j.openJobId && inDepartment(j.itemId))
  const open = jobs.data.filter(j => j.status === 'Released' && inDepartment(j.itemId))
  const done = jobs.data.filter(j => j.status === 'Completed' && inDepartment(j.itemId))
  const files = (j: Job) => <a href={`/api/jobs/${j.id}/document.pdf?lang=${lang}`} target="_blank" rel="noreferrer">{t('jobs.print')}</a>
  return (
    <>
      <div className="title"><h1>{t('jobs.title')}</h1></div>
      <div className="tabs" role="group" aria-label={t('department')}>
        {[{ id: 0, label: t('all') }, ...meta.departments.map(d => ({ id: d.id, label: named(d) }))].map(d => <button key={d.id} aria-pressed={department === d.id} onClick={() => setDepartment(d.id)}>{d.label}</button>)}
      </div>
      {action.problem}
      <h2>{t('jobs.open')}</h2>
      <Table head={[t('order'), t('product'), t('department'), '#' + t('quantity'), t('start'), t('finish'), '#' + t('jobs.worked'), '']}>
        {open.map(j => {
          const p = planned.get(j.id)
          return (
            <tr key={j.id}><td><b>{j.number}</b><small>{j.madeFor || t('stock')}</small></td><td><ItemName id={j.itemId} /></td><td>{departmentOf(j.itemId)}</td><td className="n">{num(j.quantity)}</td>
              <td>{date(p?.start ?? j.plannedStart)}{p?.waitingFor && <small className="late">{t('jobs.waiting', { n: p.waitingFor })}</small>}</td><td>{date(p?.finish ?? j.plannedFinish)}</td>
              <td className="n">{num(j.hours)} {t('hours')}</td>
              <td className="n buttons">{files(j)}
                {can('ReportJobs') && <><button onClick={() => setTiming(j)}>{t('jobs.time')}</button><button onClick={() => setFinishing(j)}>{t('jobs.finish')}</button></>}
                {can('ViewCosts') && <button onClick={() => setCosting(j)}>{t('jobs.cost')}</button>}</td></tr>
          )
        })}
      </Table>
      <h2>{t('jobs.proposed')}</h2>
      <Table head={[t('start'), t('product'), t('department'), '#' + t('quantity'), t('finish'), t('for'), '']}>
        {proposed.map(j => (
          <tr key={j.reference}><td>{date(j.start)}{j.waitingFor && <small className="late">{t('jobs.waiting', { n: j.waitingFor })}</small>}</td><td><ItemName id={j.itemId} /></td><td>{departmentOf(j.itemId)}</td>
            <td className="n">{num(j.quantity)}</td><td>{date(j.finish)}</td><td>{pegText(j.pegs, t('stock'))}</td>
            <td className="n">{can('CreateJobs') && <button disabled={action.busy} onClick={() => release(j)}>{t('jobs.release')}</button>}</td></tr>
        ))}
      </Table>
      {done.length > 0 && <><h2>{t('jobs.completed')}</h2>
        <Table head={[t('order'), t('product'), t('department'), '#' + t('jobs.finished'), t('date'), '#' + t('jobs.worked'), '']}>
          {done.map(j => <tr key={j.id}><td><b>{j.number}</b><small>{j.madeFor || t('stock')}</small></td><td><ItemName id={j.itemId} /></td><td>{departmentOf(j.itemId)}</td><td className="n">{num(j.completedQuantity)} / {num(j.quantity)}</td>
            <td>{date(j.completedOn!)}</td><td className="n">{num(j.hours)} {t('hours')}</td>
            <td className="n buttons">{files(j)}{can('ReportJobs') && <button onClick={() => setTiming(j)}>{t('jobs.time')}</button>}{can('ViewCosts') && <button onClick={() => setCosting(j)}>{t('jobs.cost')}</button>}</td></tr>)}
        </Table></>}
      {timing && <EnterTime job={timing} onClose={() => setTiming(undefined)} onDone={refresh} />}
      {finishing && <Finish job={finishing} onClose={() => setFinishing(undefined)} onDone={refresh} />}
      {costing && <Dialog title={`${t('jobs.cost')}: ${costing.number}`} onClose={() => setCosting(undefined)}><JobCost job={costing} /></Dialog>}
    </>
  )
}

function EnterTime({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const { t, meta, named, items } = useApp()
  const department = items.get(job.itemId)?.departmentId
  const centers = meta.workCenters.filter(w => w.departmentId === department)
  const [v, set] = useState({ employeeId: 0, workCenterId: centers[0]?.id ?? 0, date: meta.today, hours: 8, overtime: false })
  return (
    <Dialog title={`${t('jobs.time')}: ${job.number}`} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/jobs/${job.id}/times`, v); onDone() }}>
        <Field label={t('jobs.employee')}><select required value={v.employeeId || ''} onChange={e => set({ ...v, employeeId: Number(e.target.value) })}><option value="" />
          {[...meta.employees].sort((a, b) => Number(b.departmentId === department) - Number(a.departmentId === department)).map(e => <option key={e.id} value={e.id}>{e.name}</option>)}</select></Field>
        <Field label={t('jobs.workCenter')}><select required value={v.workCenterId || ''} onChange={e => set({ ...v, workCenterId: Number(e.target.value) })}>{centers.map(w => <option key={w.id} value={w.id}>{named(w)}</option>)}</select></Field>
        <Field label={t('date')}><input type="date" required max={meta.today} value={v.date} onChange={e => set({ ...v, date: e.target.value })} /></Field>
        <Field label={t('hours')}><NumberInput value={v.hours} max={24} step={0.25} onChange={hours => set({ ...v, hours })} /></Field>
        <label className="check"><input type="checkbox" checked={v.overtime} onChange={e => set({ ...v, overtime: e.target.checked })} />{t('jobs.overtime')}</label>
      </Form>
    </Dialog>
  )
}

function Finish({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const { t } = useApp()
  const [quantity, setQuantity] = useState(job.quantity)
  return (
    <Dialog title={`${t('jobs.finish')}: ${job.number}`} onClose={onClose}>
      <Form submit={t('jobs.finish')} onSubmit={async () => { await call('POST', `/jobs/${job.id}/complete`, { quantity }); onDone() }}>
        <Field label={t('jobs.finished')} hint={t('jobs.finishHint')}><NumberInput value={quantity} max={job.quantity} onChange={setQuantity} /></Field>
      </Form>
    </Dialog>
  )
}

function JobCost({ job }: { job: Job }) {
  const { t, money, num, meta } = useApp()
  const { data, error } = useData<{ estimated: JobCostSide; actual: JobCostSide; completedQuantity: number }>(`/jobs/${job.id}/cost`)
  if (!data) return <Loading error={error} />
  const { estimated: e, actual: a } = data
  return (
    <>
      <Table head={['', '#' + t('jobs.estimated'), '#' + t('jobs.actual')]}>
        {[...(['material', 'labour', 'machine', 'subcontract', 'overhead'] as const).filter(p => e[p] || a[p]).map(p => <tr key={p}><td>{t(`cost.${p}`)}</td><td className="n">{money(e[p])}</td><td className="n">{money(a[p])}</td></tr>),
          <tr key="total" className="sum"><td>{t('total')} (TRY)</td><td className="n">{money(e.total)}</td><td className="n">{money(a.total)}</td></tr>,
          <tr key="piece"><td>{t('jobs.perPiece')}</td><td className="n">{num(e.total / job.quantity)}</td><td className="n">{data.completedQuantity > 0 ? num(a.total / data.completedQuantity) : '–'}</td></tr>,
          <tr key="hours"><td>{t('hours')}</td><td className="n">{num(e.hours, 1)}</td><td className="n">{num(a.hours, 1)}</td></tr>]}
      </Table>
      {job.status === 'Released' && <p className="muted">{t('jobs.costHint')}</p>}
      {a.employees.length > 0 && <Table head={[t('jobs.employee'), '#' + t('hours'), '#' + t('cost.labour') + ' (TRY)']}>
        {a.employees.map(x => <tr key={x.employeeId}><td>{meta.employees.find(m => m.id === x.employeeId)?.name}</td><td className="n">{num(x.hours)}</td><td className="n">{money(x.costTry)}</td></tr>)}</Table>}
    </>
  )
}
