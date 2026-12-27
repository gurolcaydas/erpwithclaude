import { useEffect, useState } from 'react'
import { call } from '../api'
import { languages, useApp } from '../app'
import { Field, Loading, Table } from '../ui'

interface Change { id: number; at: string; by: string; action: string; entity: string; label: string; fields: { field: string; old: string | null; new: string | null }[] }
interface Changes { entries: Change[]; more: boolean; entities: string[]; people: string[] }
interface SignIns { entries: { id: number; at: string; email: string; event: string; ip: string }[]; more: boolean }

export function LogPage() {
  const { t } = useApp()
  const [tab, setTab] = useState<'changes' | 'signIns'>('changes')
  return (
    <>
      <div className="title"><h1>{t('nav.log')}</h1></div>
      <div className="tabs" role="group" aria-label={t('nav.log')}>{(['changes', 'signIns'] as const).map(x => <button key={x} aria-pressed={x === tab} onClick={() => setTab(x)}>{t(`log.${x}`)}</button>)}</div>
      {tab === 'changes' ? <ChangeList /> : <SignInList />}
    </>
  )
}

/** Loads a list page by page, and starts again when the filter changes. */
function usePages<T extends { entries: { id: number }[]; more: boolean }>(path: string) {
  const [data, setData] = useState<T>()
  const [error, setError] = useState<unknown>()
  const load = (before?: number) => call<T>('GET', path + (before ? `${path.includes('?') ? '&' : '?'}before=${before}` : ''))
  useEffect(() => {
    let current = true
    load().then(d => { if (current) setData(d) }, e => { if (current) setError(e) })
    return () => { current = false }
  }, [path])
  const more = () => load(data!.entries.at(-1)!.id).then(d => setData({ ...d, entries: [...data!.entries, ...d.entries] }), setError)
  return { data, error, more }
}

function useTime() {
  const { lang } = useApp()
  return (at: string) => new Date(at).toLocaleString(languages[lang].locale, { dateStyle: 'short', timeStyle: 'medium', timeZone: 'Europe/Istanbul' })
}

function ChangeList() {
  const { t, dynamic, lang } = useApp()
  const [entity, setEntity] = useState('')
  const [by, setBy] = useState('')
  const [text, setText] = useState('')
  const { data, error, more } = usePages<Changes>(`/logs/changes?${new URLSearchParams({ entity, by, text })}`)
  const time = useTime()
  if (!data) return <Loading error={error} />
  const name = (e: string) => dynamic('entity.' + e)
  const lists: Record<string, string[]> = { Status: ['doc.', 'quotes.', 'jobs.status.', 'maintenance.status.', 'crm.status.'], Kind: ['costs.kind.', 'books.kind.', 'doc.kind.', 'crm.kind.', 'crm.activity.'], Priority: ['crm.priority.'], Mode: ['mode.'], Role: ['role.'], Reason: ['reason.'], Type: ['items.type.', 'department.type.'], Tracking: ['items.tracking.'], Action: ['quality.action.'], Source: ['quality.source.'], Method: ['money.method.'] }
  const value = (v: string | null, field: string) => {
    if (!v) return '–'
    if (v === 'True' || v === 'False') return t(v === 'True' ? 'yes' : 'no')
    const key = lists[field]?.map(x => x + v).find(k => dynamic(k) !== k)
    return key ? dynamic(key) : v
  }
  return (
    <>
      <div className="filters">
        <Field label={t('log.record')}><select value={entity} onChange={e => setEntity(e.target.value)}><option value="">{t('all')}</option>{data.entities.map(e => [name(e), e]).sort((a, b) => a[0].localeCompare(b[0], lang)).map(([label, e]) => <option key={e} value={e}>{label}</option>)}</select></Field>
        <Field label={t('log.who')}><select value={by} onChange={e => setBy(e.target.value)}><option value="">{t('all')}</option>{data.people.map(p => <option key={p}>{p}</option>)}</select></Field>
        <Field label={t('log.search')}><input type="search" value={text} onChange={e => setText(e.target.value)} /></Field>
      </div>
      <Table head={[t('log.when'), t('log.who'), t('log.action'), t('log.record'), t('log.fields')]}>
        {data.entries.map(c => (
          <tr key={c.id}><td className="nowrap">{time(c.at)}</td><td>{c.by}</td><td><span className={`tag ${c.action === 'Added' ? 'good' : c.action === 'Deleted' ? 'bad' : 'warn'}`}>{dynamic('log.' + c.action)}</span></td>
            <td><b>{c.label}</b><small>{name(c.entity)}</small></td>
            <td><ul className="changes">{c.fields.map(f => <li key={f.field}><span>{dynamic('field.' + f.field)}</span> {c.action === 'Changed' ? <>{value(f.old, f.field)} → <b>{value(f.new, f.field)}</b></> : value(f.new ?? f.old, f.field)}</li>)}</ul></td></tr>
        ))}
      </Table>
      {data.more && <div className="actions"><button onClick={more}>{t('log.more')}</button></div>}
    </>
  )
}

function SignInList() {
  const { t, dynamic } = useApp()
  const { data, error, more } = usePages<SignIns>('/logs/sign-ins')
  const time = useTime()
  if (!data) return <Loading error={error} />
  return (
    <>
      <div className="spaced" />
      <Table head={[t('log.when'), t('email'), t('log.action'), t('log.ip')]}>
        {data.entries.map(s => <tr key={s.id}><td className="nowrap">{time(s.at)}</td><td>{s.email}</td><td><span className={`tag ${s.event === 'refused' ? 'bad' : 'good'}`}>{dynamic('log.' + s.event)}</span></td><td>{s.ip}</td></tr>)}
      </Table>
      {data.more && <div className="actions"><button onClick={more}>{t('log.more')}</button></div>}
    </>
  )
}
