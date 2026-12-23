import { useData } from '../api'
import { useApp } from '../app'
import type { PlanResponse } from '../types'
import { ItemName, Loading, Table } from '../ui'

export function WarehousePage() {
  const { t, num, money, shortDate, date } = useApp()
  const { data, error } = useData<PlanResponse>('/plan')
  if (!data) return <Loading error={error} />
  const { plan, warehouseValue: value } = data
  const max = Math.max(...(value?.weeks.map(w => w.valueTry) ?? []), 1)
  const weeks = plan.stock[0]?.weeks.map(w => w.weekStart) ?? []
  return (
    <>
      <div className="title"><h1>{t('warehouse.title')}</h1></div>
      {value && <><h2>{t('warehouse.value')}</h2>
        <div className="columns" role="img" aria-label={value.weeks.map(w => `${date(w.weekStart)}: ${money(w.valueTry)}`).join('; ')}>
          {value.weeks.map((w, i) => <div key={w.weekStart} title={`${date(w.weekStart)}: ${money(w.valueTry)} TRY`}>
            <span>{i === 0 || i === value.weeks.length - 1 || w.valueTry === max ? money(w.valueTry) : ''}</span><i style={{ height: `${(w.valueTry / max) * 150}px` }} /><small>{shortDate(w.weekStart)}</small></div>)}
        </div>
        {value.missing.length > 0 && <p className="problem">{t('error.price_missing')} {value.missing.join(', ')}</p>}</>}
      <h2>{t('warehouse.items')}</h2>
      <p className="muted">{t('warehouse.hint')}</p>
      <Table head={[t('product'), '#' + t('items.onHand'), ...weeks.map(w => '#' + shortDate(w))]}>
        {plan.stock.map(s => <tr key={s.itemId}><td><ItemName id={s.itemId} /></td><td className="n"><b>{num(s.onHand, 0)}</b></td>
          {s.weeks.map(w => <td key={w.weekStart} className={'n' + (w.closing < s.safetyStock ? ' late' : w.closing === 0 ? ' muted' : '')} title={`+${num(w.in, 1)} / −${num(w.out, 1)}`}>{num(w.closing, 0)}</td>)}</tr>)}
      </Table>
    </>
  )
}
