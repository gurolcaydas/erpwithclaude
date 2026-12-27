import { useData } from '../api'
import { useApp, type Text } from '../app'
import type { CapacityLoad } from '../types'
import { ItemName, Loading, Table } from '../ui'
import { Legend, Overview } from './Calendar'
import { SalesCharts, Tile, type Report } from './Reports'

interface Dashboard {
  openOrders: number; ordersOnTime: number; openJobs: number; openShipments: number
  attention: { kind: keyof typeof places; urgent: boolean; count: number; examples: { name: string; nameEn: string }[] }[]
  orders: { orderId: number; number: string; customer: string; itemId: number; quantity: number; promisedDate: string; daysLate: number }[]
  shipments: { id: number; reference: string; supplier: string; itemId: number; quantity: number; eta: string; late: boolean }[]
  capacity: CapacityLoad[]
}

/** Where each kind of work is done. */
const places = {
  orders_late: 'orders', shipments_late: 'supply', jobs_late: 'jobs', customers_overdue: 'money', suppliers_overdue: 'money', bills_to_book: 'costs/expenses', tickets_late: 'crm/tickets', tasks_due: 'crm/tasks',
  order_now: 'supply', lines_full: 'calendar', quality_waiting: 'quality', maintenance_due: 'maintenance', quotes_expiring: 'quotes', to_invoice: 'documents',
}

export function DashboardPage() {
  const { t, num, date, meta, can, percent, named } = useApp()
  const { data, error } = useData<Dashboard>('/dashboard')
  const costs = can('ViewCosts')
  const report = useData<Report>(costs ? '/reports?months=6' : null)
  if (!data) return <Loading error={error} />
  return (
    <>
      <div className="title"><h1>{t('nav.dashboard')}</h1><span className="muted">{date(meta.today)}</span></div>
      <dl className="tiles">
        <Tile label={t('reports.orderBook')} value={num(data.openOrders)} note={data.openOrders ? t('dashboard.onTime', { n: percent(data.ordersOnTime / data.openOrders, 0) }) : undefined} link="#/orders" />
        <Tile label={t('dashboard.openJobs')} value={num(data.openJobs)} link="#/jobs" />
        <Tile label={t('dashboard.openShipments')} value={num(data.openShipments)} link="#/supply" />
      </dl>

      <h2>{t('dashboard.attention')}</h2>
      {data.attention.length === 0 ? <p className="answer good first">{t('dashboard.allGood')}</p> : (
        <ul className="todo">{data.attention.map(a => (
          <li key={a.kind}><a href={`#/${places[a.kind]}`}><span className={`tag ${a.urgent ? 'bad' : 'warn'}`}>{num(a.count)}</span>
            <span>{t(`dashboard.${a.kind}` as Text)}<small>{a.examples.map(named).join(', ')}{a.count > a.examples.length && '…'}</small></span></a></li>))}</ul>)}

      <div className="two plain gap">
        <section><h2 className="first">{t('dashboard.nextOrders')}</h2>
          <Table head={[t('order'), t('product'), '#' + t('quantity'), t('orders.promised')]}>
            {data.orders.map(o => <tr key={o.orderId}><td><b>{o.number}</b><small>{o.customer}</small></td><td><ItemName id={o.itemId} /></td><td className="n">{num(o.quantity)}</td>
              <td className="nowrap">{date(o.promisedDate)}<small className={o.daysLate > 0 ? 'late' : ''}>{o.daysLate > 0 ? t('orders.late', { n: o.daysLate }) : t('orders.onTime')}</small></td></tr>)}</Table></section>
        <section><h2 className="first">{t('dashboard.nextShipments')}</h2>
          <Table head={[t('dashboard.shipment'), t('product'), '#' + t('quantity'), t('supply.eta')]}>
            {data.shipments.map(s => <tr key={s.id}><td><b>{s.reference}</b><small>{s.supplier}</small></td><td><ItemName id={s.itemId} /></td><td className="n">{num(s.quantity)}</td>
              <td className="nowrap">{date(s.eta)}{s.late && <small className="late">{t('dashboard.notArrived')}</small>}</td></tr>)}</Table></section>
      </div>

      {data.capacity.length > 0 && <><h2>{t('calendar.overview')}</h2><Overview capacity={data.capacity} weeks={6} choose={id => { location.hash = `#/calendar/${id}` }} /><Legend /></>}

      {costs && <><h2><a href="#/reports">{t('dashboard.lastMonths')}</a></h2>
        {report.data ? <SalesCharts data={report.data} /> : <Loading error={report.error} />}</>}
    </>
  )
}
