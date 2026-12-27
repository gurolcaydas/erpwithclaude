import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import type { ForecastState } from '../types'
import { ItemName, Loading, Table, useAction } from '../ui'

export function ForecastPage() {
  const { t, num, can, items, named, lang } = useApp()
  const { data, error, reload } = useData<ForecastState>('/forecast')
  const [typed, setTyped] = useState<Record<string, string>>({})
  const [extra, setExtra] = useState<number[]>([])
  const action = useAction()
  if (!data) return <Loading error={error} />
  const edit = can('ManageForecast')
  const shown = data.items.filter(i => i.sold || extra.includes(i.itemId) || i.months.some(m => m.quantity > 0))
  const others = data.items.filter(i => !shown.includes(i))
  const dirty = Object.keys(typed).length > 0
  const month = (m: string) => new Date(m + 'T00:00').toLocaleDateString(lang, { month: 'short', year: '2-digit' })
  const save = () => action.run(async () => {
    for (const i of shown) {
      const months = i.months.filter(m => typed[`${i.itemId}/${m.month}`] !== undefined).map(m => ({ month: m.month, quantity: Number(typed[`${i.itemId}/${m.month}`]) }))
      if (months.length > 0) await call('PUT', '/forecast', { itemId: i.itemId, months })
    }
    setTyped({})
    reload()
  })
  return (
    <>
      <div className="title"><h1>{t('nav.forecast')}</h1>{edit && <button className="primary" disabled={!dirty || action.busy} onClick={save}>{t('save')}</button>}</div>
      <p className="muted">{t('forecast.hint', { n: data.leadDays })}</p>
      {action.problem}
      <div className="month-cells"><Table head={[t('product'), '#' + t('forecast.average'), ...data.months.map(m => '#' + month(m))]}>
        {shown.map(i => <tr key={i.itemId}><td><ItemName id={i.itemId} /></td><td className="n">{num(i.averagePerMonth, 1)}</td>
          {i.months.map(m => {
            const key = `${i.itemId}/${m.month}`
            const value = typed[key] ?? String(m.quantity || '')
            return <td key={m.month} className="n">{edit ? <input type="number" min={0} step={items.get(i.itemId)?.wholeUnits ? 1 : 'any'} aria-label={`${named(items.get(i.itemId))} ${month(m.month)}`} value={value} onChange={e => setTyped({ ...typed, [key]: e.target.value })} /> : num(m.quantity)}
              {m.ordered > 0 && <small className={m.ordered > Number(value) ? 'late' : ''}>{t('forecast.ordered', { n: num(m.ordered) })}</small>}</td>
          })}</tr>)}
      </Table></div>
      {edit && others.length > 0 && <select className="spaced search" aria-label={t('forecast.add')} value="" onChange={e => setExtra([...extra, Number(e.target.value)])}><option value="">{t('forecast.add')}</option>{others.map(i => <option key={i.itemId} value={i.itemId}>{items.get(i.itemId)?.code} · {named(items.get(i.itemId))}</option>)}</select>}
    </>
  )
}
