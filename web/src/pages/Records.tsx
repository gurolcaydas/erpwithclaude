import { useState } from 'react'
import { call, useData } from '../api'
import { useApp, type Text } from '../app'
import { allTerms, type Customer, type Department, type Employee, type Line, type Route, type Shift, type Supplier, type WorkCenter } from '../types'
import { SalesPrices } from '../prices'
import { Import } from './Import'
import { Confirm, Loading, RecordForm, Table, useAction, type FieldSpec } from '../ui'

const tabs: { key: string; label: Text; needs: string[]; page: () => React.ReactNode }[] = [
  { key: 'customers', label: 'records.customers', needs: ['ManageCustomers'], page: Customers },
  { key: 'prices', label: 'prices.title', needs: ['ManageSalesPrices'], page: () => <SalesPrices /> },
  { key: 'suppliers', label: 'records.suppliers', needs: ['ManageSuppliers'], page: Suppliers },
  { key: 'factory', label: 'records.factory', needs: ['EditCalendar'], page: Factory },
  { key: 'shifts', label: 'records.shifts', needs: ['EditCalendar'], page: Shifts },
  { key: 'holidays', label: 'records.holidays', needs: ['EditCalendar'], page: Holidays },
  { key: 'employees', label: 'records.employees', needs: ['ViewPay'], page: Employees },
  { key: 'rates', label: 'records.rates', needs: ['ManageRates'], page: Rates },
  { key: 'company', label: 'records.company', needs: ['ManageCompany'], page: Company },
  { key: 'import', label: 'import.title', needs: ['ImportData'], page: Import },
]

export function RecordsPage() {
  const { t, can } = useApp()
  const visible = tabs.filter(x => x.needs.some(can))
  const [tab, setTab] = useState(() => location.hash.split('/')[2] ?? visible[0].key)
  const current = visible.find(x => x.key === tab) ?? visible[0]
  return (
    <>
      <div className="title"><h1>{t('nav.records')}</h1></div>
      <div className="tabs" role="group" aria-label={t('nav.records')}>{visible.map(x => <button key={x.key} aria-pressed={x === current} onClick={() => setTab(x.key)}>{t(x.label)}</button>)}</div>
      <current.page />
    </>
  )
}

/** Keeps which record is open in a form; an object without an id is a new one. */
function useEditor<T>(after: () => unknown) {
  const [open, setOpen] = useState<T>()
  return { open, edit: (x: T) => setOpen(x), close: () => setOpen(undefined), done: () => { setOpen(undefined); after() } }
}

function Heading({ text, add, onAdd }: { text: string; add?: string; onAdd?: () => void }) {
  return <div className="title"><h2>{text}</h2>{add && <button className="primary" onClick={onAdd}>{add}</button>}</div>
}

function Off({ active }: { active: boolean }) {
  const { t } = useApp()
  return active ? null : <span className="tag warn">{t('inactive')}</span>
}

function Customers() {
  const { t, meta, reloadMeta } = useApp()
  const { data, error, reload } = useData<Customer[]>('/customers')
  const e = useEditor<Omit<Customer, 'id' | 'code'> & { id?: number }>(() => { reload(); reloadMeta() })
  if (!data) return <Loading error={error} />
  const turkish = (c: { countryCode: string }) => c.countryCode.toUpperCase() === 'TR'
  return (
    <>
      <Heading text={t('records.customers')} add={t('customer.new')} onAdd={() => e.edit({ name: '', taxNumber: '', taxOffice: '', street: '', district: '', city: '', postalCode: '', country: 'Türkiye', countryCode: 'TR', email: '', eInvoiceUser: false, eInvoiceAlias: '', eDespatchAlias: '', paymentDays: 30, currency: 'TRY', active: true })} />
      <Table head={[t('customer'), t('customer.tax'), t('customer.address'), t('customer.invoiceType'), '']}>
        {data.map(c => <tr key={c.id}><td><b>{c.name}</b><small>{c.code} · {c.email}</small><Off active={c.active} /></td><td>{c.taxNumber}<small>{c.taxOffice}</small></td>
          <td>{c.street}<small>{[`${c.postalCode} ${c.district}`.trim(), c.city, c.country].filter(Boolean).join(', ')}</small></td>
          <td>{turkish(c) ? (c.eInvoiceUser ? 'e-Fatura' : 'e-Arşiv') : t('doc.export')}</td>
          <td className="n"><button onClick={() => e.edit(c)}>{t('edit')}</button></td></tr>)}
      </Table>
      {e.open && <RecordForm title={e.open.id ? e.open.name : t('customer.new')} start={e.open} onClose={e.close} onDone={e.done}
        save={v => e.open!.id ? call('PUT', `/customers/${e.open!.id}`, v) : call('POST', '/customers', v)} fields={[
          { key: 'name', label: t('name') }, { key: 'country', label: t('country') }, { key: 'countryCode', label: t('customer.countryCode'), hint: t('customer.countryHint') },
          { key: 'taxNumber', label: t('customer.taxNumber'), optional: true }, { key: 'taxOffice', label: t('customer.taxOffice'), optional: true },
          { key: 'street', label: t('customer.street'), optional: true }, { key: 'district', label: t('customer.district'), optional: true }, { key: 'city', label: t('city'), optional: true }, { key: 'postalCode', label: t('customer.postalCode'), optional: true },
          { key: 'email', label: t('email'), type: 'email', optional: true },
          { key: 'paymentDays', label: t('records.paymentDays'), type: 'number', step: 1, max: 365 }, { key: 'currency', label: t('customer.currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) },
          { key: 'eInvoiceUser', label: t('customer.eInvoiceUser'), type: 'check', when: turkish },
          { key: 'eInvoiceAlias', label: t('customer.invoiceAlias'), optional: true, when: v => turkish(v) && v.eInvoiceUser }, { key: 'eDespatchAlias', label: t('customer.despatchAlias'), optional: true, when: turkish },
          { key: 'active', label: t('active'), type: 'check' }]} />}
    </>
  )
}

function Suppliers() {
  const { t, meta, dynamic, num, reloadMeta } = useApp()
  const e = useEditor<Omit<Supplier, 'id' | 'routes'> & { id?: number }>(reloadMeta)
  const r = useEditor<{ supplierId: number; route: Omit<Route, 'id'> & { id?: number } }>(reloadMeta)
  const action = useAction()
  const currencies: [string, string][] = ['TRY', ...meta.currencies].map(c => [c, c])
  const number = (key: keyof Omit<Route, 'id'>, label: Text, step?: number): FieldSpec<Omit<Route, 'id'>> => ({ key, label: t(label), type: 'number', step })
  return (
    <>
      <Heading text={t('records.suppliers')} add={t('supplier.new')} onAdd={() => e.edit({ code: '', name: '', city: '', country: 'Türkiye', email: '', paymentDays: 30, active: true })} />
      {action.problem}
      <Table head={[t('supplier'), t('city'), t('supplier.routes'), '']}>
        {meta.suppliers.map(s => <tr key={s.id}><td><b>{s.name}</b><small>{s.code} · {s.email}</small><Off active={s.active} /></td><td>{s.city}<small>{s.country}</small></td>
          <td>{s.routes.map(x => <p key={x.id} className="row"><span>{dynamic('mode.' + x.mode)} · {x.terms} · {x.transitDays} + {x.customsDays} {t('days')}<small>{t('supplier.freightKg')}: {num(x.freightPerKg)} {x.currency}, {t('supplier.forwarding')}: {num(x.forwardingFee)} {x.currency}, {t('supplier.customsFee')}: {num(x.customsFeeTry)} TRY</small></span>
            <span className="buttons"><button onClick={() => r.edit({ supplierId: s.id, route: x })}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/suppliers/routes/${x.id}`); await reloadMeta() })}>{t('delete')}</button></span></p>)}</td>
          <td className="n buttons"><button onClick={() => e.edit(s)}>{t('edit')}</button><button onClick={() => r.edit({ supplierId: s.id, route: { mode: 'Road', terms: 'DAP', transitDays: 2, customsDays: 0, currency: 'TRY', originCharges: 0, freightPerKg: 0, forwardingFee: 0, insurancePct: 0, customsFeeTry: 0 } })}>{t('supplier.addRoute')}</button></td></tr>)}
      </Table>
      {e.open && <RecordForm title={e.open.id ? e.open.name : t('supplier.new')} start={e.open} onClose={e.close} onDone={e.done} save={v => e.open!.id ? call('PUT', `/suppliers/${e.open!.id}`, v) : call('POST', '/suppliers', v)}
        fields={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'city', label: t('city') }, { key: 'country', label: t('country') }, { key: 'email', label: t('email'), type: 'email', optional: true }, { key: 'paymentDays', label: t('records.paymentDays'), type: 'number', step: 1, max: 365 }, { key: 'active', label: t('active'), type: 'check' }]} />}
      {r.open && <RecordForm title={t('supplier.addRoute')} start={r.open.route} onClose={r.close} onDone={r.done} save={v => r.open!.route.id ? call('PUT', `/suppliers/routes/${r.open!.route.id}`, v) : call('POST', `/suppliers/${r.open!.supplierId}/routes`, v)}
        fields={[{ key: 'mode', label: t('items.route'), options: ['Road', 'Sea', 'Air'].map(m => [m, dynamic('mode.' + m)]) }, { key: 'terms', label: t('orders.terms'), options: allTerms.map(x => [x, x]) }, number('transitDays', 'supplier.transitDays', 1), number('customsDays', 'supplier.customsDays', 1),
          { key: 'currency', label: t('currency'), options: currencies }, number('originCharges', 'supplier.origin'), number('freightPerKg', 'supplier.freightKg'), number('forwardingFee', 'supplier.forwarding'), number('insurancePct', 'supplier.insurancePct'), number('customsFeeTry', 'supplier.customsFeeTry')]} />}
    </>
  )
}

function Factory() {
  const { t, meta, named, num, reloadMeta } = useApp()
  const dep = useEditor<{ id?: number } & Omit<Department, 'id'>>(reloadMeta)
  const center = useEditor<{ id?: number } & Pick<WorkCenter, 'code' | 'name' | 'nameEn' | 'departmentId'>>(reloadMeta)
  const line = useEditor<Partial<Line> & { workCenterId: number }>(reloadMeta)
  const [removing, setRemoving] = useState<Department>()
  const making = meta.departments.filter(d => d.type === 'Production')
  const types = (['Production', 'Support', 'Management'] as const).map((x): [string, string] => [x, t(`department.type.${x}`)])
  const names = [{ key: 'code' as const, label: t('code') }, { key: 'name' as const, label: t('name') }, { key: 'nameEn' as const, label: t('nameEn'), optional: true }]
  return (
    <>
      <div className="title"><h2>{t('records.factory')}</h2><span className="buttons">
        <button onClick={() => dep.edit({ code: '', name: '', nameEn: '', type: 'Production' })}>{t('factory.newDepartment')}</button>
        <button className="primary" onClick={() => center.edit({ code: '', name: '', nameEn: '', departmentId: 0 })}>{t('factory.newPlace')}</button></span></div>
      <p className="muted">{t('factory.hint')}</p>
      {making.map(d => (
        <section key={d.id} className="panel">
          <div className="title"><h3>{named(d)}<small>{d.code}</small></h3><span className="buttons"><button onClick={() => dep.edit(d)}>{t('edit')}</button>{!meta.workCenters.some(w => w.departmentId === d.id) && <button onClick={() => setRemoving(d)}>{t('delete')}</button>}</span></div>
          <Table head={[t('jobs.workCenter'), t('factory.line'), t('records.shifts'), '#' + t('factory.hours'), '']}>
            {meta.workCenters.filter(w => w.departmentId === d.id).flatMap(w => [
              <tr key={w.id}><td><b>{named(w)}</b><small>{w.code}</small></td><td colSpan={3} className="muted">{w.lines.length === 0 ? t('factory.noLine') : ''}</td>
                <td className="n buttons"><button onClick={() => center.edit(w)}>{t('edit')}</button><button onClick={() => line.edit({ workCenterId: w.id })}>{t('factory.addLine')}</button></td></tr>,
              ...w.lines.map(l => <tr key={`l${l.id}`}><td /><td>{named(l)}<small>{l.code}</small><Off active={l.active} /></td>
                <td>{l.shiftIds.map(id => named(meta.shifts.find(s => s.id === id))).join(', ')}{l.stations !== 1 && <small>{t('factory.stationsN', { n: num(l.stations) })}</small>}</td><td className="n">{num(l.hoursPerDay)}</td>
                <td className="n"><button onClick={() => line.edit(l)}>{t('edit')}</button></td></tr>)])}
          </Table>
        </section>
      ))}
      <h2>{t('factory.offices')}</h2>
      <p className="muted">{t('factory.officesHint')}</p>
      <Table head={[t('department'), t('department.type'), '#' + t('records.employees'), '']}>
        {meta.departments.filter(d => d.type !== 'Production').sort((a, b) => b.type.localeCompare(a.type)).map(d => <tr key={d.id}><td><b>{named(d)}</b><small>{d.code}</small></td><td>{t(`department.type.${d.type}`)}</td><td className="n">{meta.employees.filter(e => e.active && e.departmentId === d.id).length}</td>
          <td className="n buttons"><button onClick={() => dep.edit(d)}>{t('edit')}</button><button onClick={() => setRemoving(d)}>{t('delete')}</button></td></tr>)}
      </Table>
      {removing && <Confirm title={`${t('delete')}: ${named(removing)}`} text={t('factory.deleteHint')} submit={t('delete')} run={() => call('DELETE', `/departments/${removing.id}`)} onClose={() => setRemoving(undefined)} onDone={() => { setRemoving(undefined); reloadMeta() }} />}
      {dep.open && <RecordForm title={dep.open.id ? named(dep.open) : t('factory.newDepartment')} start={dep.open} fields={[...names, { key: 'type', label: t('department.type'), hint: t('department.typeHint'), options: types }]} onClose={dep.close} onDone={dep.done} save={v => dep.open!.id ? call('PUT', `/departments/${dep.open!.id}`, v) : call('POST', '/departments', v)} />}
      {center.open && <RecordForm title={center.open.id ? named(center.open) : t('factory.newPlace')} start={center.open} onClose={center.close} onDone={center.done} save={v => center.open!.id ? call('PUT', `/work-centers/${center.open!.id}`, v) : call('POST', '/work-centers', v)}
        fields={[...names, { key: 'departmentId', label: t('department'), options: making.map(d => [d.id, named(d)]) }]} />}
      {line.open && <LineForm line={line.open} onClose={line.close} onDone={line.done} />}
    </>
  )
}

function LineForm({ line, onClose, onDone }: { line: Partial<Line> & { workCenterId: number }; onClose: () => void; onDone: () => void }) {
  const { t, meta, named, num } = useApp()
  const [shiftIds, setShifts] = useState(line.shiftIds ?? [])
  const start = { code: line.code ?? '', name: line.name ?? '', nameEn: line.nameEn ?? '', stations: line.stations ?? 1, active: line.active ?? true, workCenterId: line.workCenterId }
  return (
    <RecordForm title={line.id ? line.name! : t('factory.addLine')} start={start} onClose={onClose} onDone={onDone} save={v => line.id ? call('PUT', `/lines/${line.id}`, { ...v, shiftIds }) : call('POST', '/lines', { ...v, shiftIds })}
      fields={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'workCenterId', label: t('jobs.workCenter'), options: meta.workCenters.map(w => [w.id, named(w)]) },
        { key: 'stations', label: t('factory.stations'), hint: t('factory.stationsHint'), type: 'number' }, { key: 'active', label: t('active'), type: 'check' }]}>
      <fieldset className="spaced"><legend>{t('records.shifts')}</legend>
        {meta.shifts.filter(s => s.active || shiftIds.includes(s.id)).map(s => <label key={s.id} className="check"><input type="checkbox" checked={shiftIds.includes(s.id)} onChange={e => setShifts(e.target.checked ? [...shiftIds, s.id] : shiftIds.filter(x => x !== s.id))} />{named(s)} ({s.start.slice(0, 5)}–{s.end.slice(0, 5)}, {num(s.hours)} {t('hours')})</label>)}
      </fieldset>
    </RecordForm>
  )
}

function Shifts() {
  const { t, meta, named, num, reloadMeta } = useApp()
  const e = useEditor<Omit<Shift, 'id' | 'hours'> & { id?: number }>(reloadMeta)
  const seconds = (s: string) => (s.length === 5 ? s + ':00' : s)
  return (
    <>
      <Heading text={t('records.shifts')} add={t('shift.new')} onAdd={() => e.edit({ name: '', nameEn: '', start: '08:00', end: '16:30', breakMinutes: 30, extraPayPct: 0, active: true })} />
      <Table head={[t('name'), t('start'), t('shift.end'), '#' + t('shift.break'), '#' + t('hours'), '#' + t('shift.extra'), '']}>
        {meta.shifts.map(s => <tr key={s.id}><td><b>{named(s)}</b> <Off active={s.active} /></td><td>{s.start.slice(0, 5)}</td><td>{s.end.slice(0, 5)}</td><td className="n">{s.breakMinutes}</td><td className="n">{num(s.hours)}</td><td className="n">{num(s.extraPayPct)}</td><td className="n"><button onClick={() => e.edit({ ...s, start: s.start.slice(0, 5), end: s.end.slice(0, 5) })}>{t('edit')}</button></td></tr>)}
      </Table>
      {e.open && <RecordForm title={e.open.id ? named(e.open) : t('shift.new')} start={e.open} onClose={e.close} onDone={e.done} save={v => { const body = { ...v, start: seconds(v.start), end: seconds(v.end) }; return e.open!.id ? call('PUT', `/shifts/${e.open!.id}`, body) : call('POST', '/shifts', body) }}
        fields={[{ key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'start', label: t('start'), type: 'time' }, { key: 'end', label: t('shift.end'), type: 'time', hint: t('shift.endHint') }, { key: 'breakMinutes', label: t('shift.break'), type: 'number', step: 1 }, { key: 'extraPayPct', label: t('shift.extra'), type: 'number', hint: t('shift.extraHint') }, { key: 'active', label: t('active'), type: 'check' }]} />}
    </>
  )
}

function Holidays() {
  const { t, date, meta } = useApp()
  const { data, error, reload } = useData<{ date: string; name: string }[]>('/calendar/holidays')
  const e = useEditor<{ date: string; name: string }>(reload)
  const action = useAction()
  if (!data) return <Loading error={error} />
  return (
    <>
      <Heading text={t('records.holidays')} add={t('holiday.new')} onAdd={() => e.edit({ date: '', name: '' })} />
      <p className="muted">{t('holiday.hint')}</p>
      {action.problem}
      <Table head={[t('date'), t('name'), '']}>
        {data.filter(h => h.date >= meta.today).map(h => <tr key={h.date}><td>{date(h.date)}</td><td>{h.name}</td><td className="n"><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/calendar/holidays/${h.date}`); reload() })}>{t('delete')}</button></td></tr>)}
      </Table>
      {e.open && <RecordForm title={t('holiday.new')} start={e.open} onClose={e.close} onDone={e.done} save={v => call('POST', '/calendar/holidays', v)} fields={[{ key: 'date', label: t('date'), type: 'date' }, { key: 'name', label: t('name') }]} />}
    </>
  )
}

function Employees() {
  const { t, meta, money, num, named, date, can, reloadMeta } = useApp()
  const pay = useData<{ id: number; hoursThisMonth: number; pay: { monthlyCostTry: number; workedHoursPerMonth: number; hourlyTry: number; validFrom: string } | null }[]>('/employees/pay')
  const done = () => { reloadMeta(); pay.reload() }
  const e = useEditor<Omit<Employee, 'id'> & { id?: number }>(done)
  const p = useEditor<{ id: number; monthlyCostTry: number; workedHoursPerMonth: number; validFrom: string }>(done)
  if (!pay.data) return <Loading error={pay.error} />
  const manage = can('ManageRates')
  return (
    <>
      <Heading text={t('records.employees')} add={manage ? t('employee.new') : undefined} onAdd={() => e.edit({ code: '', name: '', departmentId: 0, active: true })} />
      <Table head={[t('jobs.employee'), t('department'), '#' + t('pay.monthly') + ' (TRY)', '#' + t('pay.hourly') + ' (TRY)', t('items.validFrom'), '#' + t('pay.hours'), '']}>
        {meta.employees.map(x => {
          const row = pay.data!.find(r => r.id === x.id)
          return <tr key={x.id}><td><b>{x.name}</b><small>{x.code}</small><Off active={x.active} /></td><td>{named(meta.departments.find(d => d.id === x.departmentId))}</td>
            {row?.pay ? <><td className="n">{money(row.pay.monthlyCostTry)}</td><td className="n">{num(row.pay.hourlyTry)}</td><td>{date(row.pay.validFrom)}</td></> : <td colSpan={3} className="problem">{t('employee.noPay')}</td>}<td className="n">{num(row?.hoursThisMonth ?? 0)}</td>
            <td className="n buttons">{manage && <><button onClick={() => e.edit(x)}>{t('edit')}</button><button onClick={() => p.edit({ id: x.id, monthlyCostTry: row?.pay?.monthlyCostTry ?? 0, workedHoursPerMonth: row?.pay?.workedHoursPerMonth ?? 180, validFrom: meta.today })}>{t('employee.newPay')}</button></>}</td></tr>
        })}
      </Table>
      {e.open && <RecordForm title={e.open.id ? e.open.name : t('employee.new')} start={e.open} onClose={e.close} onDone={e.done} save={v => e.open!.id ? call('PUT', `/employees/${e.open!.id}`, v) : call('POST', '/employees', v)}
        fields={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'departmentId', label: t('department'), options: meta.departments.map(d => [d.id, named(d)]) }, { key: 'active', label: t('active'), type: 'check' }]} />}
      {p.open && <RecordForm title={`${t('employee.newPay')}: ${meta.employees.find(x => x.id === p.open!.id)?.name}`} start={p.open} onClose={p.close} onDone={p.done} save={v => call('POST', `/employees/${v.id}/pay`, v)}
        fields={[{ key: 'monthlyCostTry', label: `${t('pay.monthly')} (TRY)`, hint: t('employee.payHint'), type: 'number' }, { key: 'workedHoursPerMonth', label: t('employee.monthHours'), type: 'number' }, { key: 'validFrom', label: t('items.validFrom'), type: 'date' }]} />}
    </>
  )
}

interface RateList {
  workCenters: { id: number; workCenterId: number; labourPerHourTry: number; machinePerHourTry: number; validFrom: string; validTo: string | null }[]
  exchange: { id: number; currency: string; rateToTry: number; validFrom: string; validTo: string | null }[]
}

function Rates() {
  const { t, meta, named, num, date, reloadMeta } = useApp()
  const { data, error, reload } = useData<RateList>('/rates')
  const done = () => { reload(); reloadMeta() }
  const fx = useEditor<{ currency: string; rateToTry: number; validFrom: string }>(done)
  const wc = useEditor<{ id: number; labourPerHourTry: number; machinePerHourTry: number; validFrom: string }>(done)
  if (!data) return <Loading error={error} />
  const real = <T extends { validFrom: string; validTo: string | null }>(list: T[]) => list.filter(r => r.validFrom !== r.validTo)
  const old = (r: { validTo: string | null }) => (r.validTo && r.validTo <= meta.today ? 'muted' : '')
  return (
    <>
      <Heading text={t('rates.exchange')} add={t('rates.newExchange')} onAdd={() => fx.edit({ currency: meta.currencies[0] ?? '', rateToTry: 0, validFrom: meta.today })} />
      <Table head={[t('currency'), '#' + t('rates.toTry'), t('items.validFrom')]}>{real(data.exchange).map(r => <tr key={r.id} className={old(r)}><td>{r.currency}</td><td className="n">{num(r.rateToTry, 4)}</td><td>{date(r.validFrom)}</td></tr>)}</Table>
      <Heading text={t('rates.hourly')} />
      <p className="muted">{t('rates.hourlyHint')}</p>
      <Table head={[t('jobs.workCenter'), '#' + t('cost.labour') + ' (TRY)', '#' + t('cost.machine') + ' (TRY)', t('items.validFrom'), '']}>
        {meta.workCenters.flatMap(w => {
          const list = real(data.workCenters).filter(r => r.workCenterId === w.id)
          const add = <button onClick={() => wc.edit({ id: w.id, labourPerHourTry: list[0]?.labourPerHourTry ?? 0, machinePerHourTry: list[0]?.machinePerHourTry ?? 0, validFrom: meta.today })}>{t('rates.new')}</button>
          return list.length === 0 ? [<tr key={w.id}><td>{named(w)}</td><td colSpan={3} className="problem">{t('rates.missing')}</td><td className="n">{add}</td></tr>]
            : list.map((r, i) => <tr key={r.id} className={old(r)}><td>{i === 0 && named(w)}</td><td className="n">{num(r.labourPerHourTry)}</td><td className="n">{num(r.machinePerHourTry)}</td><td>{date(r.validFrom)}</td><td className="n">{i === 0 && add}</td></tr>)
        })}
      </Table>
      {fx.open && <RecordForm title={t('rates.newExchange')} start={fx.open} onClose={fx.close} onDone={fx.done} save={v => call('POST', '/exchange-rates', v)} fields={[{ key: 'currency', label: t('currency') }, { key: 'rateToTry', label: t('rates.toTry'), type: 'number' }, { key: 'validFrom', label: t('items.validFrom'), type: 'date' }]} />}
      {wc.open && <RecordForm title={named(meta.workCenters.find(w => w.id === wc.open!.id))} start={wc.open} onClose={wc.close} onDone={wc.done} save={v => call('POST', `/work-centers/${v.id}/rates`, v)} fields={[{ key: 'labourPerHourTry', label: `${t('cost.labour')} (TRY)`, type: 'number' }, { key: 'machinePerHourTry', label: `${t('cost.machine')} (TRY)`, type: 'number' }, { key: 'validFrom', label: t('items.validFrom'), type: 'date' }]} />}
    </>
  )
}

interface CompanyDetails {
  companyName: string; taxNumber: string; taxOffice: string; street: string; district: string; city: string; postalCode: string; email: string; overheadPct: number; overtimePct: number
  invoiceProfile: string; invoiceSeries: string; archiveSeries: string; despatchSeries: string; approvalFromTry: number | null; forecastLeadDays: number
}

function Company() {
  const { t, reloadMeta } = useApp()
  const { data, error, reload } = useData<CompanyDetails>('/company')
  const e = useEditor<CompanyDetails>(() => { reload(); reloadMeta() })
  if (!data) return <Loading error={error} />
  const fields: FieldSpec<CompanyDetails>[] = [
    { key: 'companyName', label: t('name') }, { key: 'taxNumber', label: t('customer.taxNumber') }, { key: 'taxOffice', label: t('customer.taxOffice') }, { key: 'street', label: t('customer.street') }, { key: 'district', label: t('customer.district') },
    { key: 'city', label: t('city') }, { key: 'postalCode', label: t('customer.postalCode') }, { key: 'email', label: t('email'), type: 'email', optional: true }, { key: 'overheadPct', label: t('company.overhead'), type: 'number', hint: t('company.overheadHint') }, { key: 'overtimePct', label: t('company.overtime'), type: 'number' },
    { key: 'invoiceProfile', label: t('company.profile'), options: [['TICARIFATURA', t('company.commercial')], ['TEMELFATURA', t('company.basic')]] },
    { key: 'invoiceSeries', label: t('company.invoiceSeries') }, { key: 'archiveSeries', label: t('company.archiveSeries') }, { key: 'despatchSeries', label: t('company.despatchSeries') },
    { key: 'approvalFromTry', label: t('company.approvalFrom'), type: 'number', hint: t('company.approvalHint') }, { key: 'forecastLeadDays', label: t('company.forecastDays'), type: 'number', step: 1, hint: t('company.forecastHint') },
  ]
  return (
    <>
      <Heading text={t('records.company')} add={t('edit')} onAdd={() => e.edit(data)} />
      <dl>{fields.map(f => <div key={f.key}><dt>{f.label}</dt><dd>{f.options ? f.options.find(o => o[0] === data[f.key])?.[1] : String(data[f.key]) || '–'}</dd></div>)}</dl>
      {e.open && <RecordForm title={t('records.company')} start={{ ...e.open, approvalFromTry: e.open.approvalFromTry ?? 0 }} fields={fields} onClose={e.close} onDone={e.done} save={v => call('PUT', '/company', { ...v, approvalFromTry: v.approvalFromTry || null })} />}
    </>
  )
}
