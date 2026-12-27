import { useRef, useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { Field, Loading, Table, useAction } from '../ui'

interface Report {
  sheets: { sheet: string; added: number; changed: number; same: number }[]
  problems: { sheet: string | null; row: number | null; column: string | null; code: string; about: string | null }[]
  problemCount: number; ignored: string[]; saved: boolean
}
const docs = 'https://github.com/gurolcaydas/erpwithclaude/blob/main/docs/'
const guides = { tr: docs + 'veri-tasima.md', en: docs + 'migrate.md' }
type Titles = Record<string, { title: string; columns: Record<string, string> }>

/** Loads a factory's own data from one Excel file: check first, then save. */
export function Import() {
  const { t, lang, dynamic, num, reloadItems, reloadMeta } = useApp()
  const { data: titles, error } = useData<Titles>(`/import/sheets?lang=${lang}`)
  const [file, setFile] = useState<Blob>()
  const [report, setReport] = useState<Report>()
  const latest = useRef(0)
  const action = useAction()
  if (!titles) return <Loading error={error} />

  const check = (chosen: File | undefined) => {
    const mine = ++latest.current
    setReport(undefined)
    setFile(undefined)
    if (!chosen) return
    action.run(async () => {
      // A copy, so that what is saved is what was checked, even if the file changes in between.
      const copy = new Blob([await chosen.arrayBuffer()])
      const result = await call<Report>('POST', '/import', copy)
      if (mine === latest.current) { setFile(copy); setReport(result) }
    })
  }
  const save = () => action.run(async () => {
    const result = await call<Report>('POST', '/import?save=true', file)
    setReport(result)
    if (result.saved) { reloadItems(); await reloadMeta() }
  })

  const count = report ? report.sheets.reduce((n, s) => n + s.added + s.changed, 0) : 0
  return (
    <>
      <p className="muted">{t('import.intro')}</p>
      <h2>{t('import.get')}</h2>
      <p className="files wrap"><a className="button primary" href={`/api/import/file.xlsx?lang=${lang}`}>{t('import.empty')}</a><a className="button" href={`/api/import/file.xlsx?lang=${lang}&data=true`}>{t('import.data')}</a></p>
      <p className="muted">{t('import.getHint')} <a href={guides[lang]} target="_blank" rel="noreferrer">{t('import.guide')}</a></p>
      <h2>{t('import.choose')}</h2>
      <div className="narrow">
        <Field label={t('import.file')} hint={t('import.chooseHint')}>
          {/* Emptied on every click, so that the same file can be chosen again after a correction. */}
          <input type="file" accept=".xlsx" disabled={action.busy} onClick={e => { e.currentTarget.value = '' }} onChange={e => check(e.target.files?.[0])} />
        </Field>
      </div>
      {action.busy && <p className="muted" role="status">{t(report ? 'import.saving' : 'import.checking')}…</p>}
      {action.problem}
      {report && <>
        <div className={`answer ${report.problemCount > 0 ? 'warn' : 'good'} panel`} role="status">
          <h2>{report.problemCount > 0 ? t('import.problems', { n: num(report.problemCount) }) : report.saved ? t('import.saved', { n: num(count) }) : count === 0 ? t('import.nothing') : t('import.ready', { n: num(count) })}</h2>
          {report.saved && <p>{t('import.savedHint')}</p>}
          {report.problemCount > report.problems.length && <p>{t('import.first', { n: report.problems.length })}</p>}
        </div>
        {report.problems.length > 0 && <Table head={[t('import.sheet'), '#' + t('import.row'), t('import.column'), t('import.problem')]}>
          {report.problems.map((p, i) => <tr key={i}><td>{p.sheet && titles[p.sheet].title}</td><td className="n">{p.row}</td><td>{p.sheet && p.column && titles[p.sheet].columns[p.column]}</td><td>{dynamic('error.' + p.code)}{p.about && <small>{p.about}</small>}</td></tr>)}
        </Table>}
        {report.ignored.length > 0 && <div className="answer warn panel"><p>{t('import.ignored')}</p><ul>{report.ignored.map(x => <li key={x}>{x}</li>)}</ul></div>}
        {report.problemCount === 0 && <Table head={[t('import.sheet'), '#' + t('import.added'), '#' + t('import.changed'), '#' + t('import.same')]}>
          {report.sheets.map(s => <tr key={s.sheet}><td>{titles[s.sheet].title}</td><td className="n">{num(s.added)}</td><td className="n">{num(s.changed)}</td><td className="n">{num(s.same)}</td></tr>)}
        </Table>}
        {report.problemCount === 0 && !report.saved && count > 0 && <div className="actions"><button className="primary" disabled={action.busy} onClick={save}>{t('import.save')}</button></div>}
      </>}
    </>
  )
}
