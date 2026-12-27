import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { CapacityLoad, Impact, PlannedJob, SchedulePlan } from '../types'
import { addDays, Dialog, Field, Form, Loading, useAction } from '../ui'
import { useLines } from './Jobs'
import { ImpactView, pegText } from './Supply'

interface Move { jobId: number | null; itemId: number; quantity: number; madeFor: string; start: string; lines: Record<number, number> }
/** Each step keeps the answer of the server, so undo needs no new calculation. */
interface Step { moves: Move[]; plan: SchedulePlan; impact: Impact; stamp: string }
interface Drag { key: string; x: number; y: number; scroll: number; days: number; row: number; moving: boolean }
type Bar = { key: string; job: PlannedJob; stage: number; from: string; to: string }

const DAY = 56
const LANE = 27
/** Empty days after the last job, so that work can also be moved behind it. */
const SPARE = 14
const OUTSIDE = 0

const between = (a: string, b: string) => Math.round((Date.parse(b) - Date.parse(a)) / 86400000)
const later = (a: string, b: string) => (a > b ? a : b)
const jobKey = (j: PlannedJob) => (j.openJobId ? String(j.openJobId) : j.reference)

export function SchedulePage() {
  const { t, date, items, named, can, num } = useApp()
  const names = useLines()
  const base = useData<{ plan: SchedulePlan; locked: number[] }>('/schedule')
  const [steps, setSteps] = useState<Step[]>([])
  const [focus, setFocus] = useState('')
  const [open, setOpen] = useState<string>()
  const [saved, setSaved] = useState(false)
  const action = useAction()
  const pending = steps.length > 0
  // After saving, the preview stays on screen until the saved plan is there.
  useEffect(() => setSteps([]), [base.data])
  useEffect(() => {
    if (!pending) return
    const warn = (e: BeforeUnloadEvent) => e.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [pending])
  if (!base.data) return <Loading error={base.error} />

  const now = steps.at(-1)
  const plan = now?.plan ?? base.data.plan
  const moves = now?.moves ?? []
  const locked = new Set(base.data.locked)
  const mayMove = (j: PlannedJob) => can('ScheduleJobs') && !locked.has(j.openJobId ?? 0) && ((j.openJobId ?? 0) > 0 || can('CreateJobs'))
  /** The place of a job in the list of moves. A job that is new gets the ids -1, -2 and so on. */
  const moveOf = (j: PlannedJob) => ((j.openJobId ?? 0) < 0 ? -j.openJobId! - 1 : moves.findIndex(m => m.jobId !== null && m.jobId === j.openJobId))
  const linesOf = (j: PlannedJob) => Object.fromEntries(j.stages.filter(s => s.lineId).map(s => [names.lines.get(s.lineId!)!.workCenterId, s.lineId!])) as Record<number, number>
  const label = (j: PlannedJob) => `${(j.openJobId ?? 0) > 0 ? j.reference : t((j.openJobId ?? 0) < 0 ? 'schedule.newJob' : 'schedule.proposed')} · ${named(items.get(j.itemId))}`

  const move = (j: PlannedJob, start: string, lines: Record<number, number>) => action.run(async () => {
    const old = moveOf(j)
    const next: Move = old >= 0 ? { ...moves[old], start, lines: { ...moves[old].lines, ...lines } }
      : { jobId: j.openJobId, itemId: j.itemId, quantity: j.quantity, madeFor: pegText(j.pegs.filter(p => p.orderNumber), ''), start, lines: { ...linesOf(j), ...lines } }
    // The job moved last goes in front on its day, so it goes to the end of the list.
    const list = [...moves.filter((_, i) => i !== old), next]
    const answer = await call<Omit<Step, 'moves'>>('POST', '/schedule/preview', { moves: list })
    setSaved(false)
    setSteps([...steps, { moves: list, ...answer }])
  })
  const discard = () => { setSteps([]); base.reload() }
  const save = () => action.run(async () => {
    await call('POST', '/schedule', { moves, stamp: now!.stamp })
    setSaved(true)
    base.reload()
  })

  const late = plan.orders.filter(o => o.daysLate > 0)
  const worse = now?.impact.orders.filter(o => o.after.daysLate > o.before.daysLate) ?? []
  const better = now?.impact.orders.filter(o => o.after.daysLate < o.before.daysLate) ?? []
  const created = moves.filter(m => m.jobId === null).length
  const last = moves.at(-1)
  const lastJob = last && plan.jobs.find(j => moveOf(j) === moves.length - 1)
  /** The line itself had no free hours between the wanted day and the start. Otherwise the job waits for a part. */
  const lineBusy = last && lastJob && plan.capacity.find(c => c.lineId === lastJob.stages[0]?.lineId)?.days.filter(d => d.date >= last.start && d.date < lastJob.start).every(d => d.plannedHours >= d.availableHours - 0.01)
  const chosen = plan.jobs.find(j => jobKey(j) === open)
  const chip = (o: { number: string; daysLate: number }) => (
    <button key={o.number} className="order" aria-pressed={focus === o.number} title={t('schedule.focus', { n: o.number })} onClick={() => setFocus(focus === o.number ? '' : o.number)}>
      <b>{o.number}</b> {o.daysLate > 0 ? t('orders.late', { n: o.daysLate }) : t('orders.onTime')}</button>)

  return (
    <>
      <div className="title"><h1>{t('nav.schedule')}</h1><a href="#/calendar">{t('nav.calendar')}</a></div>
      <p className="muted first">{t(can('ScheduleJobs') ? 'schedule.hint' : 'schedule.viewHint')} {t('schedule.rule')}</p>
      <section className={`answer schedule-answer ${now ? (worse.length ? 'bad' : 'good') : late.length ? 'warn' : 'good'}`} aria-live="polite">
        <div>
          <h2>{now ? (worse.length ? t('schedule.becomesLate', { n: worse.length }) : t('schedule.noEffect')) : late.length ? t('schedule.lateNow', { n: late.length }) : t('schedule.noneLate')}</h2>
          <p>{(now ? worse.map(x => x.after) : late).map(chip)}</p>
          {better.length > 0 && <p>{t('schedule.getsBetter', { n: better.length })}: {better.map(x => chip(x.after))}</p>}
          {now && last && lastJob && lastJob.start > last.start && <p>{lastJob.lastPartId && lastJob.partsReady > last.start && !lineBusy
            ? t('schedule.waitsPart', { job: label(lastJob), date: date(lastJob.start), part: named(items.get(lastJob.lastPartId)) }) : t('schedule.waitsLine', { job: label(lastJob), date: date(lastJob.start) })}</p>}
          {now && <p>{t('schedule.moved', { n: moves.length })}. {created > 0 && t('schedule.newJobs', { n: created })}</p>}
          {!now && saved && <p>{t('schedule.saved')}</p>}
        </div>
        {now && <div className="inline"><button disabled={action.busy} onClick={() => setSteps(steps.slice(0, -1))}>{t('schedule.undo')}</button><button disabled={action.busy} onClick={discard}>{t('schedule.discard')}</button>
          <button className="primary" disabled={action.busy} onClick={save}>{t('schedule.save')}</button></div>}
      </section>
      {action.problem}
      {plan.jobs.length === 0 ? <p className="muted">{t('schedule.empty')}</p>
        : <Board plan={plan} focus={focus} busy={action.busy} mayMove={mayMove} moved={j => moveOf(j) >= 0} label={label} onOpen={setOpen}
          onDrop={(b, days, line) => {
            const target = b.stage === 0 ? addDays(b.from, days) : addDays(b.job.start, days)
            move(b.job, later(target, plan.date), line ? { [names.lines.get(line)!.workCenterId]: line } : {})
          }} />}
      <ul className="legend">
        {(['open', 'proposed', 'unsaved', 'lateBar'] as const).map(k => <li key={k}><i className={`bar-key ${k}`}>{k === 'lateBar' && '!'}</i>{t(`schedule.${k}`)}</li>)}
        <li><i className="closed-key" />{t('schedule.closed')}</li><li><i className="used-key" />{t('schedule.used')}</li>
      </ul>
      {now && <ImpactView impact={now.impact} />}
      {chosen && <Details key={open} job={chosen} label={label(chosen)} movable={mayMove(chosen)} locked={locked.has(chosen.openJobId ?? 0)} lines={linesOf(chosen)} onClose={() => setOpen(undefined)}
        wanted={moves[moveOf(chosen)]?.start ?? chosen.start} onMove={(start, lines) => { setOpen(undefined); move(chosen, start, lines) }} text={num(chosen.quantity)} />}
    </>
  )
}

function Board({ plan, focus, busy, mayMove, moved, label, onOpen, onDrop }: {
  plan: SchedulePlan; focus: string; busy: boolean; mayMove: (j: PlannedJob) => boolean; moved: (j: PlannedJob) => boolean; label: (j: PlannedJob) => string
  onOpen: (key: string) => void; onDrop: (bar: Bar, days: number, line: number) => void
}) {
  const { t, lang, meta, items, named, num, date, shortDate, weekday, month } = useApp()
  const names = useLines()
  const scroller = useRef<HTMLDivElement>(null)
  const rows = useRef(new Map<number, HTMLElement>())
  const [drag, setDrag] = useState<Drag>()
  const dragged = useRef(false)

  const end = plan.jobs.reduce((d, j) => j.stages.reduce((x, s) => later(x, s.to), d), plan.date)
  const count = between(plan.date, end) + 1 + SPARE
  const days = Array.from({ length: count }, (_, i) => addDays(plan.date, i))
  const late = new Set(plan.orders.filter(o => o.daysLate > 0).map(o => o.number))
  const bars = new Map<number, Bar[]>()
  for (const job of plan.jobs) job.stages.forEach((s, stage) => {
    const row = s.lineId ?? OUTSIDE
    bars.set(row, [...(bars.get(row) ?? []), { key: `${job.reference}/${stage}`, job, stage, from: s.from, to: s.to }])
  })
  const all = [...bars.values()].flat()
  const lines = meta.workCenters.flatMap(w => plan.capacity.filter(c => c.workCenterId === w.id).map(c => ({ id: c.lineId, name: names.line(c.lineId), center: named(w), centerId: w.id, load: c as CapacityLoad | undefined })))
  if (bars.has(OUTSIDE)) lines.push({ id: OUTSIDE, name: t('jobs.outside'), center: '', centerId: OUTSIDE, load: undefined })
  const current = drag && all.find(b => b.key === drag.key)
  const home = current ? current.job.stages[current.stage].lineId ?? OUTSIDE : OUTSIDE
  const centerOf = (row: number) => lines.find(l => l.id === row)?.centerId

  const down = (e: ReactPointerEvent, b: Bar) => {
    dragged.current = false
    if (busy || e.button !== 0 || !mayMove(b.job)) return
    e.currentTarget.setPointerCapture(e.pointerId)
    setDrag({ key: b.key, x: e.clientX, y: e.clientY, scroll: scroller.current!.scrollLeft, days: 0, row: b.job.stages[b.stage].lineId ?? OUTSIDE, moving: false })
  }
  const over = (e: ReactPointerEvent, b: Bar) => {
    if (!drag || drag.key !== b.key) return
    if (!drag.moving && Math.hypot(e.clientX - drag.x, e.clientY - drag.y) < 5) return
    dragged.current = true
    const box = scroller.current!
    const { left, right } = box.getBoundingClientRect()
    if (e.clientX > right - 40) box.scrollLeft += 14
    else if (e.clientX < left + 220 && e.clientX < drag.x) box.scrollLeft -= 14
    const shift = Math.round((e.clientX - drag.x + box.scrollLeft - drag.scroll) / DAY)
    const under = [...rows.current].find(([, el]) => { const r = el.getBoundingClientRect(); return e.clientY >= r.top && e.clientY < r.bottom })?.[0]
    // A job can only go to a line that does the same kind of work.
    const row = under !== undefined && centerOf(under) === centerOf(home) ? under : drag.row
    setDrag({ ...drag, moving: true, row, days: Math.min(Math.max(shift, -between(plan.date, b.from)), count - 1 - between(plan.date, b.from)) })
  }
  const up = (b: Bar) => {
    if (!drag) return
    if (drag.moving && (drag.days !== 0 || drag.row !== home)) onDrop(b, drag.days, drag.row === home ? 0 : drag.row)
    setDrag(undefined)
  }

  return (
    <div className={`board scroll${busy ? ' busy' : ''}${drag?.moving ? ' dragging' : ''}`} ref={scroller}>
      <div className="board-row head"><div className="board-name" />
        <div className="board-days" style={{ width: count * DAY }}>{days.map((d, i) => {
          const day = new Date(d + 'T00:00')
          return <span key={d} className={d.endsWith('-01') || i === 0 ? 'month-start' : ''} style={{ left: i * DAY, width: DAY }}><small>{d.endsWith('-01') || i === 0 ? month(day).split(' ')[0] : weekday(day)}</small><b>{day.getDate()}</b></span>
        })}</div></div>
      {lines.map(line => {
        const ends: number[] = []
        const placed = (bars.get(line.id) ?? []).sort((a, b) => a.from.localeCompare(b.from) || a.to.localeCompare(b.to)).map(b => {
          const [from, to] = [between(plan.date, b.from), between(plan.date, b.to)]
          const free = ends.findIndex(x => x < from)
          const lane = free < 0 ? ends.length : free
          ends[lane] = to
          return { ...b, x: from, width: to - from + 1, lane }
        })
        const load = new Map(line.load?.days.map(d => [d.date, d]))
        const allowed = drag?.moving && line.centerId === centerOf(home)
        return (
          <div key={line.id} className="board-row">
            <div className="board-name"><b>{line.name}</b><small>{line.center}</small></div>
            <div className={`board-days${allowed ? (drag.row === line.id ? ' target' : ' allowed') : ''}`} ref={el => { if (el) rows.current.set(line.id, el); else rows.current.delete(line.id) }}
              style={{ width: count * DAY, minHeight: Math.max(ends.length, 1) * LANE + 13 }}>
              {line.load && days.map((d, i) => {
                const day = load.get(d)
                const closed = day ? day.availableHours <= 0 : new Date(d + 'T00:00').getDay() % 6 === 0
                return <span key={d} className={closed ? 'closed' : ''} style={{ left: i * DAY, width: DAY }}
                  title={closed ? `${date(d)}: ${t('schedule.closed')}` : day && `${date(d)}: ${num(day.plannedHours, 1)} / ${num(day.availableHours, 1)} ${t('hours')}`}>
                  {day && day.plannedHours > 0 && day.availableHours > 0 && <i style={{ width: `${Math.min(1, day.plannedHours / day.availableHours) * 100}%` }} />}</span>
              })}
              {placed.map(b => {
                const { job } = b
                const isLate = job.pegs.some(p => p.orderNumber && late.has(p.orderNumber))
                const id = job.openJobId ?? 0
                const about = [label(job), `${num(job.quantity)} ${t('for').toLocaleLowerCase(lang)} ${pegText(job.pegs, t('stock'), t('forecast.tag'))}`, `${shortDate(b.from)} – ${shortDate(b.to)}`, isLate ? t('schedule.lateBar') : '', moved(job) ? t('schedule.unsaved') : ''].filter(x => x).join('\n')
                return (
                  <button key={b.key} title={about} aria-label={about.replaceAll('\n', ', ')} style={{ left: b.x * DAY + 2, width: b.width * DAY - 4, top: b.lane * LANE + 3 }}
                    className={['bar', id ? 'open' : 'proposed', moved(job) && 'unsaved', isLate && 'lateBar', !mayMove(job) && 'fixed', drag?.moving && drag.key === b.key && 'lifted', focus && !job.pegs.some(p => p.orderNumber === focus) && 'dim'].filter(x => x).join(' ')}
                    onPointerDown={e => down(e, b)} onPointerMove={e => over(e, b)} onPointerUp={() => up(b)} onPointerCancel={() => setDrag(undefined)} onClick={() => { if (!dragged.current) onOpen(jobKey(job)) }}>
                    {isLate && <b aria-hidden>!</b>}{id > 0 ? `${job.reference} ` : ''}{b.width > 1 || id <= 0 ? items.get(job.itemId)?.code : ''} {b.width > 1 && `×${num(job.quantity)}`}</button>
                )
              })}
              {drag?.moving && current && drag.row === line.id && <div className="bar ghost" style={{ left: (between(plan.date, current.from) + drag.days) * DAY + 2, width: (between(current.from, current.to) + 1) * DAY - 4, top: 3 }}>{shortDate(addDays(current.from, drag.days))}</div>}
            </div>
          </div>
        )
      })}
    </div>
  )
}

function Details({ job, label, text, movable, locked, lines, wanted, onClose, onMove }: {
  job: PlannedJob; label: string; text: string; movable: boolean; locked: boolean; lines: Record<number, number>; wanted: string; onClose: () => void; onMove: (start: string, lines: Record<number, number>) => void
}) {
  const { t, date, shortDate, meta, named, items } = useApp()
  const names = useLines()
  const [start, setStart] = useState(later(wanted, meta.today))
  const [chosen, setChosen] = useState(lines)
  return (
    <Dialog title={label} onClose={onClose}>
      <dl className="first"><div><dt>{t('quantity')}</dt><dd>{text}</dd></div><div><dt>{t('for')}</dt><dd>{pegText(job.pegs, t('stock'), t('forecast.tag'))}</dd></div>
        <div><dt>{t('schedule.partsReady')}</dt><dd>{date(job.partsReady)}{job.lastPartId && <small> {named(items.get(job.lastPartId))}</small>}</dd></div><div><dt>{t('finish')}</dt><dd>{date(job.finish)}</dd></div></dl>
      <ol>{job.stages.map((s, i) => <li key={i}><b>{s.lineId ? names.line(s.lineId) : t('jobs.outside')}</b> {shortDate(s.from)}{s.to !== s.from && ` – ${shortDate(s.to)}`}</li>)}</ol>
      {locked && <p className="muted">{t('schedule.locked')}</p>}
      {movable && <Form submit={t('schedule.preview')} onSubmit={async () => onMove(start, chosen)}>
        <Field label={t('jobs.earliest')}><input type="date" required min={meta.today} value={start} onChange={e => setStart(e.target.value)} /></Field>
        {Object.entries(chosen).map(([center, line]) => <Field key={center} label={names.center(Number(center))}><select value={line} onChange={e => setChosen({ ...chosen, [center]: Number(e.target.value) })}>
          {meta.workCenters.find(w => w.id === Number(center))?.lines.filter(l => (l.active && l.hoursPerDay > 0) || l.id === line).map(l => <option key={l.id} value={l.id}>{named(l)}</option>)}</select></Field>)}
      </Form>}
    </Dialog>
  )
}
