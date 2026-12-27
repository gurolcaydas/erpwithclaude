import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { Dialog, Field, Form, Loading, RecordForm, Table } from '../ui'

interface UserList { users: { id: number; email: string; name: string; role: string; active: boolean; approvalLimitTry: number }[]; roles: Record<string, string[]>; permissions: string[] }

export function UsersPage() {
  const { t, dynamic, me, money } = useApp()
  const { data, error, reload } = useData<UserList>('/users')
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<UserList['users'][0]>()
  if (!data) return <Loading error={error} />
  const roles = Object.keys(data.roles)
  return (
    <>
      <div className="title"><h1>{t('users.title')}</h1><button className="primary" onClick={() => setCreating(true)}>{t('users.new')}</button></div>
      <Table head={[t('name'), t('email'), t('users.role'), '#' + t('users.limit'), t('status'), '']}>
        {data.users.map(u => <tr key={u.id}><td>{u.name}</td><td>{u.email}</td>
          <td>{dynamic('role.' + u.role)}</td><td className="n">{u.role === 'Admin' ? t('users.noLimit') : u.approvalLimitTry > 0 ? `${money(u.approvalLimitTry)} TRY` : '–'}</td><td><span className={`tag ${u.active ? 'good' : 'warn'}`}>{t(u.active ? 'active' : 'inactive')}</span></td>
          <td className="n">{u.name !== me.name && <button onClick={() => setEditing(u)}>{t('edit')}</button>}</td></tr>)}
      </Table>
      <h2>{t('users.permissions')}</h2>
      <Table head={['', ...roles.map(r => dynamic('role.' + r))]}>
        {data.permissions.map(p => <tr key={p}><td>{dynamic('perm.' + p)}</td>{roles.map(r => <td key={r}>{data.roles[r].includes(p) ? <span className="yes">✓ <span className="sr">{t('yes')}</span></span> : <span className="sr">{t('no')}</span>}</td>)}</tr>)}
      </Table>
      {editing && <RecordForm title={editing.name} start={{ ...editing, newPassword: '' }} onClose={() => setEditing(undefined)} onDone={() => { setEditing(undefined); reload() }} save={v => call('PUT', `/users/${editing.id}`, v)}
        fields={[{ key: 'name', label: t('name') }, { key: 'role', label: t('users.role'), options: roles.map(r => [r, dynamic('role.' + r)]) }, { key: 'approvalLimitTry', label: t('users.limitTry'), type: 'number', hint: t('users.limitHint'), when: v => v.role !== 'Admin' }, { key: 'newPassword', label: t('users.newPassword'), type: 'password', optional: true, hint: t('users.newPasswordHint') }, { key: 'active', label: t('users.active'), type: 'check' }]} />}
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
