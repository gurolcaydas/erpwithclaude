import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { Dialog, Field, Form, Loading, Table, useAction } from '../ui'

interface UserList { users: { id: number; email: string; name: string; role: string; active: boolean }[]; roles: Record<string, string[]>; permissions: string[] }

export function UsersPage() {
  const { can } = useApp()
  return <>{can('ManageUsers') && <Users />}{can('ViewPay') && <Pay />}</>
}

function Users() {
  const { t, dynamic } = useApp()
  const { data, error, reload } = useData<UserList>('/users')
  const [creating, setCreating] = useState(false)
  const action = useAction()
  if (!data) return <Loading error={error} />
  const roles = Object.keys(data.roles)
  const change = (id: number, role: string, active: boolean) => action.run(async () => { await call('PUT', `/users/${id}`, { role, active }); reload() })
  return (
    <>
      <div className="title"><h1>{t('users.title')}</h1><button className="primary" onClick={() => setCreating(true)}>{t('users.new')}</button></div>
      {action.problem}
      <Table head={[t('name'), t('email'), t('users.role'), t('users.active')]}>
        {data.users.map(u => <tr key={u.id}><td>{u.name}</td><td>{u.email}</td>
          <td><select aria-label={`${t('users.role')}: ${u.name}`} value={u.role} onChange={e => change(u.id, e.target.value, u.active)}>{roles.map(r => <option key={r} value={r}>{dynamic('role.' + r)}</option>)}</select></td>
          <td><input type="checkbox" aria-label={`${t('users.active')}: ${u.name}`} checked={u.active} onChange={e => change(u.id, u.role, e.target.checked)} /></td></tr>)}
      </Table>
      <h2>{t('users.permissions')}</h2>
      <Table head={['', ...roles.map(r => dynamic('role.' + r))]}>
        {data.permissions.map(p => <tr key={p}><td>{dynamic('perm.' + p)}</td>{roles.map(r => <td key={r}>{data.roles[r].includes(p) ? <span className="yes">✓ <span className="sr">{t('yes')}</span></span> : <span className="sr">{t('no')}</span>}</td>)}</tr>)}
      </Table>
      {creating && <NewUser roles={roles} onClose={() => setCreating(false)} onDone={() => { setCreating(false); reload() }} />}
    </>
  )
}

function NewUser({ roles, onClose, onDone }: { roles: string[]; onClose: () => void; onDone: () => void }) {
  const { t, dynamic } = useApp()
  const [v, set] = useState({ email: '', name: '', role: 'Production', password: '' })
  return (
    <Dialog title={t('users.new')} onClose={onClose}>
      <Form submit={t('save')} onSubmit={async () => { await call('POST', '/users', v); onDone() }}>
        <Field label={t('name')}><input required value={v.name} onChange={e => set({ ...v, name: e.target.value })} /></Field>
        <Field label={t('email')}><input type="email" required value={v.email} onChange={e => set({ ...v, email: e.target.value })} /></Field>
        <Field label={t('users.role')}><select value={v.role} onChange={e => set({ ...v, role: e.target.value })}>{roles.map(r => <option key={r} value={r}>{dynamic('role.' + r)}</option>)}</select></Field>
        <Field label={t('password')} hint={t('users.passwordHint')}><input type="password" autoComplete="new-password" required minLength={10} value={v.password} onChange={e => set({ ...v, password: e.target.value })} /></Field>
      </Form>
    </Dialog>
  )
}

function Pay() {
  const { t, meta, money, num, named } = useApp()
  const { data, error } = useData<{ id: number; monthlyCostTry: number; hourlyTry: number; hoursThisMonth: number }[]>('/employees/pay')
  if (!data) return <Loading error={error} />
  return (
    <>
      <h2>{t('pay.title')}</h2>
      <Table head={[t('jobs.employee'), t('department'), '#' + t('pay.monthly') + ' (TRY)', '#' + t('pay.hourly') + ' (TRY)', '#' + t('pay.hours')]}>
        {data.map(p => { const e = meta.employees.find(x => x.id === p.id); return <tr key={p.id}><td>{e?.name}</td><td>{named(meta.departments.find(d => d.id === e?.departmentId))}</td><td className="n">{money(p.monthlyCostTry)}</td><td className="n">{num(p.hourlyTry)}</td><td className="n">{num(p.hoursThisMonth)}</td></tr> })}
      </Table>
    </>
  )
}
