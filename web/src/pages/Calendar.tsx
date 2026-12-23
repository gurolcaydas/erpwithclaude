import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { CapacityDay, CapacityWeek, PlanResponse } from '../types'
import { Loading, Table, useAction } from '../ui'

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const load = (d: CapacityDay) => (d.availableHours ? d.plannedHours / d.availableHours : 0)

/** One hue, darker is busier; over capacity has its own colour and always a text label too. */
const shade = (x: number) => (x > 1.0001 ? 'over' : x > 0.75 ? 's4' : x > 0.5 ? 's3' : x > 0.25 ? 's2' : x > 0 ? 's1' : 's0')

export function CalendarPage() {
  const { t, meta, named, month, weekday, num, can, date } = useApp()
  const plan = useData<PlanResponse>('/plan')
  const holidays = useData<{ date: string; name: string }[]>('/calendar/holidays')
  const [center, setCenter] = useState(meta.workCenters[0].id)
  const [offset, setOffset] = useState(0)
  const action = useAction()
  if (!plan.data || !holidays.data) return <Loading error={plan.error ?? holidays.error} />
  const capacity = plan.data.plan.capacity.find(c => c.workCenterId === center)!
  const days = new Map(capacity.days.map(d => [d.date, d]))
  const names = new Map(holidays.data.map(h => [h.date, h.name]))
  const today = new Date(meta.today + 'T00:00')
  const first = new Date(today.getFullYear(), today.getMonth() + offset, 1)
  const cells = Array.from({ length: 42 }, (_, i) => new Date(first.getFullYear(), first.getMonth(), 1 - ((first.getDay() + 6) % 7) + i)).filter((_, i, all) => all[Math.floor(i / 7) * 7].getMonth() === first.getMonth() || all[Math.floor(i / 7) * 7 + 6].getMonth() === first.getMonth())
  const busy = capacity.weeks.filter(w => w.advice !== 'Fits')
  const saturday = (day: string, working: boolean) => action.run(async () => { await call('POST', '/calendar/saturdays', { date: day, working }); plan.reload() })
  return (
    <>
      <div className="title"><h1>{t('calendar.title')}</h1></div>
      <div className="tabs" role="group" aria-label={t('jobs.workCenter')}>
        {meta.workCenters.map(w => <button key={w.id} aria-pressed={w.id === center} onClick={() => setCenter(w.id)}>{named(meta.departments.find(d => d.id === w.departmentId))}<small>{named(w)}</small></button>)}
      </div>
      <section className={'answer ' + (busy.length ? 'warn' : 'good')}><h2>{t('calendar.answer')}</h2><p>{busy.length ? t('calendar.need', { n: busy.length }) : t('calendar.noNeed')}</p></section>
      {action.problem}
      <div className="title"><h2>{month(first)}</h2><span><button disabled={offset === 0} onClick={() => setOffset(offset - 1)}>{t('calendar.prev')}</button> <button onClick={() => setOffset(offset + 1)}>{t('calendar.next')}</button></span></div>
      <div className="month">
        {cells.slice(0, 7).map(d => <b key={d.getDay()}>{weekday(d)}</b>)}
        {cells.map(d => {
          const key = iso(d)
          const c = days.get(key)
          const outside = d.getMonth() !== first.getMonth()
          const holiday = names.get(key)
          const closed = c ? !c.working : d.getDay() % 6 === 0 || !!holiday
          const x = c ? load(c) : 0
          const isSaturday = d.getDay() === 6 && key >= meta.today && !holiday
          return (
            <div key={key} className={`day ${outside ? 'outside' : closed ? 'closed' : shade(x)}`} title={c?.working ? `${date(key)}: ${num(c.plannedHours, 1)} / ${num(c.availableHours, 1)} ${t('hours')}` : holiday ?? date(key)}>
              <span>{d.getDate()}</span>
              {!outside && <>
                {holiday ? <small>{holiday}</small> : closed ? <small>{t('calendar.off')}</small> : c && x > 0 && <strong>%{num(x * 100, 0)}{x > 1.0001 && <small>{t('calendar.over')}</small>}</strong>}
                {isSaturday && c && can('EditCalendar') && <button disabled={action.busy} onClick={() => saturday(key, closed)}>{t(closed ? 'calendar.workSaturday' : 'calendar.cancelSaturday')}</button>}</>}
            </div>
          )
        })}
      </div>
      <ul className="legend"><li>{t('calendar.load')}:</li>{[['s0', t('calendar.free')], ['s1', '%1–25'], ['s2', '%26–50'], ['s3', '%51–75'], ['s4', '%76–100'], ['over', t('calendar.over')]].map(([c, label]) => <li key={c}><i className={c} />{label}</li>)}</ul>

      <h2>{t('calendar.weekly')}</h2>
      <Weeks weeks={capacity.weeks} />
    </>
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
