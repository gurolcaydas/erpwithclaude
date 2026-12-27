import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { CapacityDay, CapacityLoad, CapacityWeek, MaintenanceState, PlanResponse } from '../types'
import { ItemName, Loading, RecordForm, Table, useAction, useHash } from '../ui'
import { pegText } from './Supply'

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const load = (d: CapacityDay) => (d.availableHours ? d.plannedHours / d.availableHours : 0)

/** One hue, darker is busier; over capacity has its own colour and always a text label too. */
const shade = (x: number) => (x > 1.0001 ? 'over' : x > 0.75 ? 's4' : x > 0.5 ? 's3' : x > 0.25 ? 's2' : x > 0 ? 's1' : 's0')

export function CalendarPage() {
  const { t, meta, named, month, weekday, num, percent, can, date, reloadMeta } = useApp()
  const plan = useData<PlanResponse>('/plan')
  const holidays = useData<{ date: string; name: string }[]>('/calendar/holidays')
  const maintenance = useData<MaintenanceState>('/maintenance')
  const [chosen, setChosen] = useState(Number(useHash()[1]) || undefined)
  const [offset, setOffset] = useState(0)
  const [changing, setChanging] = useState<{ date: string; hours: number; note: string; changed: boolean }>()
  const action = useAction()
  if (!plan.data || !holidays.data) return <Loading error={plan.error ?? holidays.error} />
  const all = plan.data.plan.capacity
  const capacity = all.find(c => c.lineId === chosen) ?? all[0]
  if (!capacity) return <><h1>{t('calendar.title')}</h1><p className="muted">{t('factory.noLine')}</p></>
  const line = meta.workCenters.flatMap(w => w.lines).find(l => l.id === capacity.lineId)
  const exceptions = new Map(line?.days.map(d => [d.date, d]))
  const days = new Map(capacity.days.map(d => [d.date, d]))
  const names = new Map(holidays.data.map(h => [h.date, h.name]))
  const today = new Date(meta.today + 'T00:00')
  const first = new Date(today.getFullYear(), today.getMonth() + offset, 1)
  const cells = Array.from({ length: 42 }, (_, i) => new Date(first.getFullYear(), first.getMonth(), 1 - ((first.getDay() + 6) % 7) + i)).filter((_, i, all) => all[Math.floor(i / 7) * 7].getMonth() === first.getMonth() || all[Math.floor(i / 7) * 7 + 6].getMonth() === first.getMonth())
  const work = (day: string) => maintenance.data?.work.filter(w => w.lineId === capacity.lineId && w.date === day) ?? []
  const busy = capacity.weeks.filter(w => w.advice !== 'Fits')
  const jobs = plan.data.plan.jobs.flatMap(j => j.stages.filter(s => s.lineId === capacity.lineId).map(s => ({ ...j, ...s }))).sort((a, b) => a.from.localeCompare(b.from))
  const edit = can('EditCalendar')
  const refresh = async () => { setChanging(undefined); await reloadMeta(); plan.reload() }
  const saturday = (day: string, working: boolean) => action.run(async () => { await call('POST', '/calendar/saturdays', { date: day, working }); plan.reload() })
  return (
    <>
      <div className="title"><h1>{t('calendar.title')}</h1>{edit && <a href="#/records/factory">{t('calendar.editLines')}</a>}</div>
      <h2 className="first">{t('calendar.overview')}</h2>
      <Overview capacity={all} chosen={capacity.lineId} choose={setChosen} />
      <h2>{named(line)}<small>{named(meta.workCenters.find(w => w.id === capacity.workCenterId))}</small></h2>
      <section className={'answer first ' + (busy.length ? 'warn' : 'good')}><h2>{t('calendar.answer')}</h2><p>{busy.length ? t('calendar.need', { n: busy.length }) : t('calendar.noNeed')}</p></section>
      {action.problem}
      <div className="title"><h2>{month(first)}</h2><span><button disabled={offset === 0} onClick={() => setOffset(offset - 1)}>{t('calendar.prev')}</button> <button onClick={() => setOffset(offset + 1)}>{t('calendar.next')}</button></span></div>
      {edit && <p className="muted">{t('calendar.dayHint')}</p>}
      <div className="month">
        {cells.slice(0, 7).map(d => <b key={d.getDay()}>{weekday(d)}</b>)}
        {cells.map(d => {
          const key = iso(d)
          const c = days.get(key)
          const outside = d.getMonth() !== first.getMonth()
          const holiday = names.get(key)
          const exception = exceptions.get(key)
          const closed = c ? !c.working : d.getDay() % 6 === 0 || !!holiday
          const x = c ? load(c) : 0
          const isSaturday = d.getDay() === 6 && key >= meta.today && !holiday && !exception
          return (
            <div key={key} className={`day ${outside ? 'outside' : closed ? 'closed' : shade(x)}`} title={c?.working ? `${date(key)}: ${num(c.plannedHours, 1)} / ${num(c.availableHours, 1)} ${t('hours')}` : holiday ?? date(key)}>
              {edit && !outside && c ? <button className="date" aria-label={`${t('calendar.changeDay')}: ${date(key)}`} onClick={() => setChanging({ date: key, hours: exception?.hours ?? (work(key).length ? (line?.hoursPerDay ?? 0) : c.availableHours), note: exception?.note ?? '', changed: !!exception })}>{d.getDate()}</button> : <span>{d.getDate()}</span>}
              {!outside && <>
                {exception && <small>{exception.note || t('calendar.special')} ({num(exception.hours)} {t('hours')})</small>}
                {work(key).map((w, i) => <a key={i} className="service" href="#/maintenance">{t('nav.maintenance')}: {named(w)} ({num(w.hours, 1)} {t('hours')})</a>)}
                {holiday ? <small>{holiday}</small> : closed ? !exception && !work(key).length && <small>{t('calendar.off')}</small> : c && x > 0 && <strong>{percent(x, 0)}{x > 1.0001 && <small>{t('calendar.over')}</small>}</strong>}
                {isSaturday && c && edit && <button disabled={action.busy} onClick={() => saturday(key, closed)}>{t(closed ? 'calendar.workSaturday' : 'calendar.cancelSaturday')}</button>}</>}
            </div>
          )
        })}
      </div>
      <Legend />

      <h2>{t('calendar.jobs')}</h2>
      <Table head={[t('start'), t('finish'), t('order'), t('product'), '#' + t('quantity'), t('for')]}>
        {jobs.map((j, i) => <tr key={i}><td>{date(j.from)}</td><td>{date(j.to)}</td><td>{j.openJobId ? j.reference : <span className="muted">{t('calendar.proposal')}</span>}</td><td><ItemName id={j.itemId} /></td><td className="n">{num(j.quantity)}</td><td>{pegText(j.pegs, t('stock'))}</td></tr>)}
      </Table>
      <h2>{t('calendar.weekly')}</h2>
      <Weeks weeks={capacity.weeks} />
      {changing && <RecordForm title={`${named(line)}, ${date(changing.date)}`} start={changing} onClose={() => setChanging(undefined)} onDone={refresh} save={v => call('PUT', `/lines/${capacity.lineId}/days`, v)}
        fields={[{ key: 'hours', label: t('calendar.dayHours'), type: 'number', hint: t('calendar.dayHoursHint') }, { key: 'note', label: t('supply.reason'), optional: true }]}>
        {changing.changed && <p><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/lines/${capacity.lineId}/days/${changing.date}`); await refresh() })}>{t('calendar.normalDay')}</button></p>}
      </RecordForm>}
    </>
  )
}

export function Legend() {
  const { t } = useApp()
  return <ul className="legend"><li>{t('calendar.load')}:</li>{[['s0', t('calendar.free')], ['s1', '%1–25'], ['s2', '%26–50'], ['s3', '%51–75'], ['s4', '%76–100'], ['over', t('calendar.over')]].map(([c, label]) => <li key={c}><i className={c} />{label}</li>)}</ul>
}

/** All lines side by side: which one is free, and when. */
export function Overview({ capacity, chosen, choose, weeks: count = 12 }: { capacity: CapacityLoad[]; chosen?: number; weeks?: number; choose: (id: number) => void }) {
  const { t, meta, named, num, percent, shortDate, date } = useApp()
  const lines = new Map(meta.workCenters.flatMap(w => w.lines).map(l => [l.id, l]))
  const weeks = capacity[0].weeks.slice(0, count)
  return (
    <div className="scroll"><table className="heat">
      <thead><tr><th>{t('factory.line')}</th>{weeks.map(w => <th key={w.weekStart}>{shortDate(w.weekStart)}</th>)}</tr></thead>
      <tbody>{capacity.map(c => (
        <tr key={c.lineId}><th><button className="link" aria-pressed={c.lineId === chosen} onClick={() => choose(c.lineId)}>{named(lines.get(c.lineId))}</button><small>{named(meta.workCenters.find(w => w.id === c.workCenterId))}</small></th>
          {c.weeks.slice(0, count).map(w => {
            const x = w.availableHours ? w.plannedHours / w.availableHours : w.plannedHours ? 2 : 0
            const text = w.plannedHours === 0 ? t(w.availableHours ? 'calendar.free' : 'calendar.off') : percent(x, 0)
            return <td key={w.weekStart} className={w.availableHours || w.plannedHours ? shade(x) : 'off'} title={`${named(lines.get(c.lineId))}, ${date(w.weekStart)}: ${num(w.plannedHours, 1)} / ${num(w.availableHours, 1)} ${t('hours')}`}>{text}</td>
          })}</tr>))}</tbody>
    </table></div>
  )
}

function Weeks({ weeks }: { weeks: CapacityWeek[] }) {
  const { t, num, date } = useApp()
  const shown = weeks.filter(w => w.plannedHours > 0)
  const max = Math.max(...weeks.map(w => Math.max(w.plannedHours, w.availableHours + w.saturdayHours)), 1)
  return (
    <Table head={[t('calendar.week'), <span key="k" className="keys"><i className="bar" />{t('calendar.planned')}<i className="cap" />{t('calendar.capacity')}<i className="cap dashed" />{t('calendar.withSaturday')}</span>, '#' + t('calendar.planned'), '#' + t('calendar.capacity'), t('status')]}>
      {shown.map(w => (
        <tr key={w.weekStart}><td>{date(w.weekStart)}</td>
          <td className="wide"><div className="meter" title={`${num(w.plannedHours, 1)} / ${num(w.availableHours, 1)} ${t('hours')}`}>
            <i style={{ width: `${(w.plannedHours / max) * 100}%` }} /><b style={{ left: `${(w.availableHours / max) * 100}%` }} />
            {w.saturdayHours > 0 && <b className="dashed" style={{ left: `${((w.availableHours + w.saturdayHours) / max) * 100}%` }} />}</div></td>
          <td className="n">{num(w.plannedHours, 1)}</td><td className="n">{num(w.availableHours, 1)}</td>
          <td><span className={`tag ${w.advice === 'Fits' ? 'good' : w.advice === 'WorkSaturday' ? 'warn' : 'bad'}`}>{t(`calendar.${w.advice}`)}</span></td></tr>
      ))}
    </Table>
  )
}
