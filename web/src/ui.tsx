import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useApp } from './app'
import type { Cost } from './types'

export function Dialog({ title, onClose, wide, children }: { title: string; onClose: () => void; wide?: boolean; children: ReactNode }) {
  const { t } = useApp()
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => { ref.current!.showModal() }, [])
  return (
    <dialog ref={ref} className={wide ? 'wide' : ''} onCancel={e => { e.preventDefault(); onClose() }}>
      <header><h2>{title}</h2><button className="quiet" onClick={onClose}>{t('close')}</button></header>
      {children}
    </dialog>
  )
}

/** Runs an action, shows its error in place, and blocks a second click while it runs. */
export function useAction() {
  const { error } = useApp()
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState('')
  const run = async (action: () => Promise<unknown>) => {
    setBusy(true)
    setProblem('')
    try { await action() } catch (e) { setProblem(error(e)) } finally { setBusy(false) }
  }
  return { busy, run, problem: problem && <p className="problem" role="alert">{problem}</p> }
}

export function Form({ submit, onSubmit, children, extra }: { submit: string; onSubmit: () => Promise<unknown>; children: ReactNode; extra?: ReactNode }) {
  const action = useAction()
  return (
    <form onSubmit={(e: FormEvent) => { e.preventDefault(); action.run(onSubmit) }}>
      <div className="fields">{children}</div>
      {action.problem}
      <div className="actions">{extra}<button className="primary" disabled={action.busy}>{submit}</button></div>
    </form>
  )
}

export function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return <label className="field"><span>{label}</span>{children}{hint && <small>{hint}</small>}</label>
}

export function NumberInput({ value, onChange, min = 0, step = 'any', max }: { value: number; onChange: (n: number) => void; min?: number; max?: number; step?: number | 'any' }) {
  const [text, setText] = useState(String(value))
  useEffect(() => { setText(old => (Number(old) === value ? old : String(value))) }, [value])
  return <input type="number" required min={min} max={max} step={step} value={text} onChange={e => { setText(e.target.value); if (e.target.value !== '') onChange(Number(e.target.value)) }} />
}

export function Loading({ error: e }: { error?: unknown }) {
  const { t, error } = useApp()
  return e ? <p className="problem" role="alert">{error(e)}</p> : <p className="muted">{t('loading')}…</p>
}

export function Picture({ id, small }: { id: number; small?: boolean }) {
  const { items, t } = useApp()
  const item = items.get(id)
  const size = small ? 'picture small' : 'picture'
  return item?.hasPicture ? <img className={size} src={`/api/items/${id}/picture`} alt="" /> : <span className={size}>{small ? '' : t('items.noPicture')}</span>
}

export function ItemName({ id }: { id: number }) {
  const { items, named } = useApp()
  const item = items.get(id)
  return <a className="item" href={`#/items/${id}`}><Picture id={id} small /><span><b>{named(item)}</b><small>{item?.code}</small></span></a>
}

export function Table({ head, children, empty }: { head: ReactNode[]; children: ReactNode[]; empty?: boolean }) {
  const { t } = useApp()
  return (
    <div className="scroll">
      <table>
        <thead><tr>{head.map((h, i) => <th key={i} className={typeof h === 'string' && h.startsWith('#') ? 'n' : ''}>{typeof h === 'string' ? h.replace(/^#/, '') : h}</th>)}</tr></thead>
        <tbody>{empty ?? children.length === 0 ? <tr><td colSpan={head.length} className="muted">{t('none')}</td></tr> : children}</tbody>
      </table>
    </div>
  )
}

export const costParts = ['material', 'freight', 'duty', 'fees', 'labour', 'machine', 'subcontract', 'overhead'] as const

export function CostLines({ cost, quantity }: { cost: Cost; quantity?: number }) {
  const { t, money, num } = useApp()
  return (
    <table className="lines"><tbody>
      {costParts.filter(p => cost[p] !== 0).map(p => <tr key={p}><td>{t(`cost.${p}`)}</td><td className="n">{money(cost[p])}</td>{quantity && <td className="n muted">{num(cost[p] / quantity)}</td>}</tr>)}
      <tr className="sum"><td>{t('total')} (TRY)</td><td className="n">{money(cost.total)}</td>{quantity && <td className="n">{num(cost.total / quantity)}</td>}</tr>
    </tbody></table>
  )
}
