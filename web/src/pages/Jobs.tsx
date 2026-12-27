import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { LotPicker } from '../scan'
import type { BomNode, BomVersion, Card, Job, Lot, JobCostSide, JobReasons, PlannedJob, PlanResponse } from '../types'
import { Confirm, Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, Table } from '../ui'
import { useProducts } from './Orders'
import { pegText } from './Supply'

type Draft = { id?: number; number?: string; itemId: number; quantity: number; start: string; madeFor: string; lines: Record<number, number>; bomVersionId?: number | null }

export function useLines() {
  const { meta, named } = useApp()
  const lines = new Map(meta.workCenters.flatMap(w => w.lines).map(l => [l.id, l]))
  return { lines, center: (id: number | null) => named(meta.workCenters.find(w => w.id === id)), line: (id: number | null) => named(id ? lines.get(id) : undefined) }
}

export function JobsPage() {
  const { t, date, shortDate, num, can, meta, named, items, lang, reloadItems } = useApp()
  const names = useLines()
  const plan = useData<PlanResponse>('/plan')
  const jobs = useData<Job[]>('/jobs')
  const [department, setDepartment] = useState(0)
  const [draft, setDraft] = useState<Draft>()
  const [timing, setTiming] = useState<Job>()
  const [finishing, setFinishing] = useState<Job>()
  const [costing, setCosting] = useState<Job>()
  const [stopping, setStopping] = useState<Job>()
  const [using, setUsing] = useState<Job>()
  if (!plan.data || !jobs.data) return <Loading error={plan.error ?? jobs.error} />
  const departmentOfCenter = (id: number | null) => meta.workCenters.find(w => w.id === id)?.departmentId
  // A department sees every job that passes through it, not only those it starts.
  const passes = (itemId: number, centers: (number | null | undefined)[]) => !department || items.get(itemId)?.departmentId === department || centers.some(c => c && departmentOfCenter(c) === department)
  const planned = new Map(plan.data.plan.jobs.filter(j => j.openJobId).map(j => [j.openJobId, j]))
  const close = () => { setDraft(undefined); setTiming(undefined); setFinishing(undefined); setStopping(undefined); setUsing(undefined) }
  const refresh = () => { close(); plan.reload(); jobs.reload(); reloadItems() }
  const proposed = plan.data.plan.jobs.filter(j => !j.openJobId && passes(j.itemId, j.stages.map(s => names.lines.get(s.lineId ?? 0)?.workCenterId)))
  const own = jobs.data.filter(j => passes(j.itemId, j.steps.map(s => s.workCenterId)))
  const open = own.filter(j => j.status === 'Released')
  const closed = own.filter(j => j.status !== 'Released')
  const files = (j: Job) => <><a href={`/api/jobs/${j.id}/document.pdf?lang=${lang}`} target="_blank" rel="noreferrer">{t('jobs.print')}</a> <a href={j.status === 'Completed' && items.get(j.itemId)?.tracking !== 'None' ? `/api/labels.pdf?source=${j.number}&lang=${lang}` : `/api/labels.pdf?jobId=${j.id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a></>
  const linesOf = (list: { workCenterId: number | null | undefined; lineId: number | null }[]) => Object.fromEntries(list.filter(x => x.workCenterId && x.lineId).map(x => [x.workCenterId, x.lineId])) as Record<number, number>
  const release = (j: PlannedJob) => setDraft({ itemId: j.itemId, quantity: j.quantity, start: j.start, madeFor: pegText(j.pegs.filter(p => p.orderNumber), ''), lines: linesOf(j.stages.map(s => ({ workCenterId: names.lines.get(s.lineId ?? 0)?.workCenterId, lineId: s.lineId }))) })
  return (
    <>
      <div className="title"><h1>{t('jobs.title')}</h1>{can('CreateJobs') && <button className="primary" onClick={() => setDraft({ itemId: 0, quantity: 1, start: meta.today, madeFor: '', lines: {} })}>{t('jobs.new')}</button>}</div>
      <div className="tabs" role="group" aria-label={t('department')}>
        {[{ id: 0, label: t('all') }, ...meta.departments.filter(d => d.type === 'Production').map(d => ({ id: d.id, label: named(d) }))].map(d => <button key={d.id} aria-pressed={department === d.id} onClick={() => setDepartment(d.id)}>{d.label}</button>)}
      </div>
      <h2>{t('jobs.open')}</h2>
      <Table head={[t('order'), t('product'), '#' + t('quantity'), t('jobs.subJobs'), t('start'), t('finish'), '#' + t('jobs.worked'), '']}>
        {open.map(j => {
          const p = planned.get(j.id)
          const next = j.steps.find(s => !s.doneOn)
          return (
            <tr key={j.id}><td><b>{j.number}</b><small>{j.madeFor || t('stock')}</small>{j.bomVersion && <small>{t('versions.n', { n: j.bomVersion })}</small>}</td><td><ItemName id={j.itemId} /></td><td className="n">{num(j.quantity)}</td>
              <td><ol className="steps">{j.steps.map(s => <li key={s.id} className={s.doneOn ? 'done' : s === next ? 'now' : ''}>{named(s)}<small>{s.workCenterId ? names.line(s.lineId) || names.center(s.workCenterId) : t('jobs.outside')}{s.doneOn && ` · ${t('jobs.stepDone', { n: num(s.goodQuantity!), d: shortDate(s.doneOn) })}`}</small></li>)}</ol></td>
              <td>{date(p?.start ?? j.plannedStart)}{p?.waitingFor && <small className="late">{t('jobs.waiting', { n: p.waitingFor })}</small>}</td><td>{date(p?.finish ?? j.plannedFinish)}</td>
              <td className="n">{num(j.hours)} {t('hours')}</td>
              <td className="n"><div className="buttons wrap">{files(j)}
                {can('ReportJobs') && <><button onClick={() => setTiming(j)}>{t('jobs.time')}</button>{j.partsTaken && <button onClick={() => setUsing(j)}>{t('jobs.parts')}</button>}{next && !next.workCenterId && can('ManageSubcontracting') && <a href="#/subcontract">{t('nav.subcontract')}</a>}<button className="primary" onClick={() => setFinishing(j)}>{t(j.steps.length > 1 ? 'jobs.finishStep' : 'jobs.finish')}</button></>}
                {can('ViewCosts') && <button onClick={() => setCosting(j)}>{t('jobs.cost')}</button>}
                {can('CreateJobs') && !j.partsTaken && <><button onClick={() => setDraft({ ...j, start: j.plannedStart, lines: linesOf(j.steps) })}>{t('edit')}</button><button onClick={() => setStopping(j)}>{t('jobs.stop')}</button></>}</div></td></tr>
          )
        })}
      </Table>
      <h2>{t('jobs.proposed')}</h2>
      <Table head={[t('start'), t('product'), '#' + t('quantity'), t('jobs.path'), t('finish'), t('for'), '']}>
        {proposed.map(j => (
          <tr key={j.reference}><td>{date(j.start)}{j.waitingFor && <small className="late">{t('jobs.waiting', { n: j.waitingFor })}</small>}</td><td><ItemName id={j.itemId} /></td>
            <td className="n">{num(j.quantity)}</td><td>{j.stages.map((s, i) => <small key={i}><b>{s.lineId ? names.line(s.lineId) : t('jobs.outside')}</b> {shortDate(s.from)}{s.to !== s.from && ` – ${shortDate(s.to)}`}</small>)}</td><td>{date(j.finish)}</td><td>{pegText(j.pegs, t('stock'), t('forecast.tag'))}</td>
            <td className="n">{can('CreateJobs') && <button onClick={() => release(j)}>{t('jobs.release')}</button>}</td></tr>
        ))}
      </Table>
      {closed.length > 0 && <><h2>{t('jobs.completed')}</h2>
        <Table head={[t('order'), t('product'), '#' + t('jobs.finished'), t('status'), '#' + t('jobs.worked'), '']}>
          {closed.map(j => <tr key={j.id}><td><b>{j.number}</b><small>{j.madeFor || t('stock')}</small></td><td><ItemName id={j.itemId} /></td><td className="n">{num(j.completedQuantity)} / {num(j.quantity)}</td>
            <td>{j.status === 'Cancelled' ? <span className="tag bad">{t('jobs.stopped')}</span> : <span className="tag good">{t('jobs.done')}</span>}{j.completedOn && <small>{date(j.completedOn)}</small>}</td><td className="n">{num(j.hours)} {t('hours')}</td>
            <td className="n buttons">{j.status === 'Completed' && <>{files(j)}{can('ReportJobs') && <><button onClick={() => setTiming(j)}>{t('jobs.time')}</button><button onClick={() => setUsing(j)}>{t('jobs.parts')}</button></>}{can('ViewCosts') && <button onClick={() => setCosting(j)}>{t('jobs.cost')}</button>}</>}</td></tr>)}
        </Table></>}
      {draft && <JobForm draft={draft} onClose={close} onDone={refresh} />}
      {timing && <EnterTime job={timing} onClose={close} onDone={refresh} />}
      {finishing && <Finish job={finishing} onClose={close} onDone={refresh} />}
      {using && <PartsUsed job={using} onClose={close} onDone={refresh} />}
      {stopping && <Confirm title={`${t('jobs.stop')}: ${stopping.number}`} text={t('jobs.stopHint')} submit={t('jobs.stop')} run={() => call('POST', `/jobs/${stopping.id}/cancel`)} onClose={close} onDone={refresh} />}
      {costing && <Dialog title={`${t('jobs.cost')}: ${costing.number}`} onClose={() => setCosting(undefined)}><JobCost job={costing} /></Dialog>}
    </>
  )
}

function JobForm({ draft, onClose, onDone }: { draft: Draft; onClose: () => void; onDone: () => void }) {
  const { t, items, meta, named, date } = useApp()
  const names = useLines()
  const products = useProducts()
  const [v, set] = useState(draft)
  const card = useData<Card>(v.itemId ? `/items/${v.itemId}/card` : null)
  const versions = useData<BomVersion[]>(v.itemId ? `/items/${v.itemId}/bom-versions` : null)
  const centers = [...new Set(card.data?.steps.map(s => s.workCenterId).filter(c => c !== null))]
  const save = () => {
    const body = { ...v, lines: Object.fromEntries(Object.entries(v.lines).filter(([, line]) => line)) }
    return draft.id ? call('PUT', `/jobs/${draft.id}`, body) : call('POST', '/jobs', body)
  }
  return (
    <Dialog title={draft.number ?? t('jobs.release')} onClose={onClose}>
      <Form submit={t(draft.id ? 'save' : 'jobs.release')} onSubmit={async () => { await save(); onDone() }}>
        <Fields value={v} set={set} fields={[
          { key: 'itemId', label: t('product'), options: products(v.itemId).filter(([id]) => (draft.itemId ? id === draft.itemId : items.get(id)?.type === 'Make')) },
          { key: 'quantity', label: t('quantity'), type: 'number' }, { key: 'start', label: t('jobs.earliest'), type: 'date' }, { key: 'madeFor', label: t('for'), hint: t('jobs.madeForHint'), optional: true }]} />
        {(versions.data?.length ?? 0) > 1 && <Field label={t('items.bom')}><select value={v.bomVersionId ?? ''} onChange={e => set({ ...v, bomVersionId: Number(e.target.value) || null })}><option value="">{t('versions.byDate')}</option>
          {versions.data!.map(x => <option key={x.id} value={x.id}>{t('versions.n', { n: x.number })} · {date(x.validFrom)}{x.note && ` · ${x.note}`}</option>)}</select></Field>}
        {centers.map(id => <Field key={id} label={names.center(id)}>
          <select value={v.lines[id] ?? ''} onChange={e => set({ ...v, lines: { ...v.lines, [id]: Number(e.target.value) } })}><option value="">{t('jobs.anyLine')}</option>
            {meta.workCenters.find(w => w.id === id)?.lines.filter(l => l.active || l.id === v.lines[id]).map(l => <option key={l.id} value={l.id}>{named(l)}</option>)}</select></Field>)}
      </Form>
    </Dialog>
  )
}

function EnterTime({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const { t, meta, named, percent } = useApp()
  const names = useLines()
  const centers = [...new Set(job.steps.map(s => s.workCenterId).filter(c => c !== null))]
  const now = job.steps.find(s => !s.doneOn && s.workCenterId)?.workCenterId ?? centers[0] ?? 0
  const shiftsOf = (center: number) => {
    const line = names.lines.get(job.steps.find(s => s.workCenterId === center)?.lineId ?? 0)
    return meta.shifts.filter(s => s.active && (!line || line.shiftIds.includes(s.id)))
  }
  const [v, set] = useState({ employeeId: 0, workCenterId: now, shiftId: (shiftsOf(now)[0]?.id ?? null) as number | null, date: meta.today, hours: 8, overtime: false })
  const department = meta.workCenters.find(w => w.id === v.workCenterId)?.departmentId
  const employees = meta.employees.filter(e => e.active).sort((a, b) => Number(b.departmentId === department) - Number(a.departmentId === department))
  return (
    <Dialog title={`${t('jobs.time')}: ${job.number}`} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', `/jobs/${job.id}/times`, v); onDone() }}>
        <Fields value={v} set={x => set(x.workCenterId === v.workCenterId ? x : { ...x, shiftId: shiftsOf(x.workCenterId)[0]?.id ?? null })} fields={[
          { key: 'employeeId', label: t('jobs.employee'), options: employees.map(e => [e.id, e.name]) }, { key: 'workCenterId', label: t('jobs.workCenter'), options: centers.map(c => [c, names.center(c)]) },
          { key: 'shiftId', label: t('jobs.shift'), optional: true, options: [[null, '–'], ...meta.shifts.filter(s => s.active).map((s): [number, string] => [s.id, `${named(s)}${s.extraPayPct ? ` (+${percent(s.extraPayPct / 100)})` : ''}`])] },
          { key: 'date', label: t('date'), type: 'date', max: meta.today }, { key: 'hours', label: t('field.Hours'), type: 'number', min: -24, max: 24, step: 0.25, hint: t('jobs.hoursHint') }, { key: 'overtime', label: t('jobs.overtime'), type: 'check' }]} />
      </Form>
    </Dialog>
  )
}

export function Finish({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const { t, named, items } = useApp()
  const left = job.steps.filter(s => !s.doneOn)
  const available = job.steps.filter(s => s.doneOn).at(-1)?.goodQuantity ?? job.quantity
  const [quantity, setQuantity] = useState(available)
  const [everything, setEverything] = useState(left.length <= 1)
  const next = left[1]
  // Parts leave the stock with the first step, so their numbers are asked then.
  const bom = useData<{ tree: BomNode }>(job.partsTaken ? null : `/items/${job.itemId}/bom${job.bomVersionId ? `?versionId=${job.bomVersionId}` : ''}`)
  const numbered = bom.data?.tree.components.filter(c => items.get(c.itemId)?.tracking !== 'None').map(c => c.itemId) ?? []
  const [lots, setLots] = useState<Lot[]>([])
  return (
    <Dialog title={`${job.number}: ${left[0] && !everything ? named(left[0]) : t('jobs.finish')}`} onClose={onClose}>
      <Form submit={t(everything ? 'jobs.finish' : 'jobs.finishStep')} onSubmit={async () => { await call('POST', everything ? `/jobs/${job.id}/complete` : `/jobs/${job.id}/steps/${left[0].id}/finish`, { quantity, lots: lots.map(l => l.id) }); onDone() }}>
        <Field label={t('jobs.finished')} hint={t('jobs.available', { n: available })}><NumberInput value={quantity} max={available} step={items.get(job.itemId)?.wholeUnits ? 1 : 'any'} onChange={setQuantity} /></Field>
        {left.length > 1 && <label className="check"><input type="checkbox" checked={everything} onChange={e => setEverything(e.target.checked)} />{t('jobs.finishAll')}</label>}
        <p className="full muted">{next && !everything ? t('jobs.handOver', { n: named(next) }) : t(job.partsTaken ? 'jobs.lastHint' : 'jobs.finishHint')}{next && !everything && !job.partsTaken && ` ${t('jobs.takesParts')}`}{everything && items.get(job.itemId)?.inspect && ` ${t('quality.willHold')}`}</p>
        {numbered.length > 0 && <LotPicker itemIds={numbered} value={lots} onChange={setLots} />}
      </Form>
    </Dialog>
  )
}

/** What the job really took from stock. Only the difference is moved. */
function PartsUsed({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const { t, num, items, unit } = useApp()
  const products = useProducts()
  const { data, error } = useData<{ itemId: number; planned: number; used: number }[]>(`/jobs/${job.id}/parts`)
  const [changed, setChanged] = useState<Record<number, number>>({})
  const [note, setNote] = useState('')
  const rows = [...(data ?? []), ...Object.keys(changed).map(Number).filter(id => !data?.some(p => p.itemId === id)).map(itemId => ({ itemId, planned: 0, used: 0 }))]
  return (
    <Dialog title={`${t('jobs.parts')}: ${job.number}`} onClose={onClose} wide>
      {!data ? <Loading error={error} /> : <Form submit={t('save')} onSubmit={async () => { await call('PUT', `/jobs/${job.id}/parts`, { parts: Object.entries(changed).map(([id, quantity]) => ({ itemId: Number(id), quantity })), note }); onDone() }}>
        <p className="full muted">{t('jobs.partsHint')}</p>
        <div className="full"><Table head={[t('jobs.part'), '#' + t('jobs.planned'), '#' + t('jobs.used')]}>
          {rows.map(p => <tr key={p.itemId} className="entry"><td><ItemName id={p.itemId} /></td><td className="n">{num(p.planned)} {unit(items.get(p.itemId)?.stockUnit ?? '')}</td>
            <td className="n"><NumberInput label={`${t('jobs.used')} ${items.get(p.itemId)?.code}`} step={items.get(p.itemId)?.wholeUnits ? 1 : 'any'} value={changed[p.itemId] ?? p.used} onChange={n => setChanged({ ...changed, [p.itemId]: n })} /></td></tr>)}</Table></div>
        <Field label={t('jobs.otherPart')}><select value="" onChange={e => setChanged({ ...changed, [Number(e.target.value)]: 0 })}><option value="" />{products(0).filter(([id]) => id !== job.itemId && !rows.some(p => p.itemId === id)).map(([id, label]) => <option key={id} value={id}>{label}</option>)}</select></Field>
        <Field label={t('jobs.partsReason')}><input required value={note} onChange={e => setNote(e.target.value)} /></Field>
      </Form>}
    </Dialog>
  )
}

const reasons = ['materialPrice', 'materialUse', 'labourHours', 'pay', 'machine', 'subcontract', 'overhead', 'scrap'] as const

function JobCost({ job }: { job: Job }) {
  const { t, money, num, meta, date } = useApp()
  const { data, error } = useData<{ estimated: JobCostSide; actual: JobCostSide; plannedCostOn: string | null; good: number; noTime: boolean; reasons: JobReasons | null }>(`/jobs/${job.id}/cost`)
  if (!data) return <Loading error={error} />
  const { estimated: e, actual: a, reasons: why } = data
  const signed = (n: number) => (Math.round(n) > 0 ? '+' : '') + money(Math.round(n) || 0)
  return (
    <>
      <Table head={['', '#' + t('jobs.planned'), '#' + t('jobs.actual')]}>
        {[...(['material', 'labour', 'machine', 'subcontract', 'overhead'] as const).filter(p => e[p] || a[p]).map(p => <tr key={p}><td>{t(`cost.${p}`)}</td><td className="n">{money(e[p])}</td><td className="n">{money(a[p])}</td></tr>),
          <tr key="total" className="sum"><td>{t('total')} (TRY)</td><td className="n">{money(e.total)}</td><td className="n">{money(a.total)}</td></tr>,
          <tr key="piece"><td>{t('jobs.perPiece')}</td><td className="n">{num(e.total / job.quantity)}</td><td className="n">{data.good > 0 ? num(a.total / data.good) : '–'}</td></tr>,
          <tr key="hours"><td>{t('hours')}</td><td className="n">{num(e.hours, 1)}</td><td className="n">{num(a.hours, 1)}</td></tr>]}
      </Table>
      <p className="muted">{data.plannedCostOn ? t('jobs.plannedOn', { d: date(data.plannedCostOn) }) : t('jobs.notPlanned')}{job.status === 'Released' && ` ${t('jobs.costHint')}`}</p>
      {data.noTime && <p className="answer warn">{t('jobs.noTime')}</p>}
      {why && <><h3>{t('jobs.why')}</h3>
        <Table head={[t('jobs.reason'), '#TRY']}>
          {[...reasons.filter(r => Math.round(why[r])).map(r => <tr key={r}><td>{t(`jobs.reason.${r}`)}</td><td className={'n' + (why[r] > 0 ? ' late' : '')}>{signed(why[r])}</td></tr>),
            <tr key="total" className="sum"><td>{t('jobs.difference', { n: num(data.good) })}</td><td className="n">{signed(why.total)}</td></tr>]}</Table></>}
      {a.employees.length > 0 && <Table head={[t('jobs.employee'), '#' + t('hours'), '#' + t('cost.labour') + ' (TRY)']}>
        {a.employees.map(x => <tr key={x.employeeId}><td>{meta.employees.find(m => m.id === x.employeeId)?.name}</td><td className="n">{num(x.hours)}</td><td className="n">{money(x.costTry)}</td></tr>)}</Table>}
    </>
  )
}
