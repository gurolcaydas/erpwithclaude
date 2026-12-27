import { useState } from 'react'
import { call, useData } from '../api'
import { useApp, type Text } from '../app'
import { ScanField } from '../scan'
import type { CustomerReturn, Found, Inspection, Lot, QualityCheck, TraceNode } from '../types'
import { usePlaces } from '../places'
import { Dialog, Field, Fields, Form, ItemName, Loading, NumberInput, RecordForm, Table, useAction, useHash } from '../ui'

const tabs: { key: string; label: Text; page: (p: { id: number }) => React.ReactNode }[] = [
  { key: 'checks', label: 'quality.checks', page: Inspections }, { key: 'lots', label: 'lots.title', page: Lots }, { key: 'returns', label: 'returns.title', page: Returns },
]

export function QualityPage() {
  const { t } = useApp()
  const [, tab, id] = useHash()
  const current = tabs.find(x => x.key === tab) ?? tabs[0]
  return (
    <>
      <div className="title"><h1>{t('nav.quality')}</h1></div>
      <div className="tabs" role="group" aria-label={t('nav.quality')}>{tabs.map(x => <button key={x.key} aria-pressed={x === current} onClick={() => { location.hash = `#/quality/${x.key}` }}>{t(x.label)}</button>)}</div>
      <current.page key={current.key} id={Number(id ?? 0)} />
    </>
  )
}

function Inspections() {
  const { t, date, num, can, named, dynamic, reloadItems } = useApp()
  const { data, error, reload } = useData<Inspection[]>('/inspections')
  const [open, setOpen] = useState<Inspection>()
  if (!data) return <Loading error={error} />
  const limits = (c: { min: number | null; max: number | null; unit: string }) => `${c.min ?? '…'}–${c.max ?? '…'} ${c.unit}`
  const numbers = (i: Inspection) => i.lots.length > 0 && <small>{i.lots.slice(0, 3).map(l => l.number + (l.supplierNumber && ` (${l.supplierNumber})`)).join(', ')}{i.lots.length > 3 && ` +${i.lots.length - 3}`}</small>
  return (
    <>
      <h2>{t('quality.waiting')}</h2><p className="muted">{t('quality.waitingHint')}</p>
      <Table head={[t('quality.inspection'), t('product'), '#' + t('quantity'), t('quality.from'), t('quality.since'), '']}>
        {data.filter(i => !i.doneOn).map(i => <tr key={i.id}><td><b>{i.number}</b>{numbers(i)}</td><td><ItemName id={i.itemId} /></td><td className="n">{num(i.quantity)}</td><td>{dynamic('quality.source.' + i.source)}<small>{i.reference}</small></td><td>{date(i.createdOn)}</td>
          <td className="n">{can('InspectGoods') && <button className="primary" onClick={() => setOpen(i)}>{t('quality.check')}</button>}</td></tr>)}
      </Table>
      <h2>{t('quality.done')}</h2>
      <Table head={[t('quality.inspection'), t('product'), '#' + t('quality.passed'), '#' + t('quality.rejected'), t('quality.results'), t('money.note')]}>
        {data.filter(i => i.doneOn).map(i => <tr key={i.id}><td><b>{i.number}</b><small>{dynamic('quality.source.' + i.source)} {i.reference}</small>{numbers(i)}</td><td><ItemName id={i.itemId} /></td><td className="n">{num(i.quantity - i.rejected)}</td>
          <td className="n">{i.rejected > 0 && <><b className="late">{num(i.rejected)}</b><small>{dynamic('quality.action.' + i.action)}</small></>}</td>
          <td>{i.results.map(r => <small key={r.id} className={r.ok ? '' : 'late'}>{r.ok ? '✓' : '✗'} {named(r)}{r.measured !== null && `: ${num(r.measured, 4)} (${limits(r)})`}</small>)}</td><td>{i.note}<small>{date(i.doneOn!)} · {i.doneBy}</small></td></tr>)}
      </Table>
      {open && <Inspect inspection={open} onClose={() => setOpen(undefined)} onDone={() => { setOpen(undefined); reload(); reloadItems() }} />}
    </>
  )
}

const failed = (c: QualityCheck, a: { measured: number | null; ok: boolean | null }) => (c.min !== null || c.max !== null ? a.measured !== null && ((c.min !== null && a.measured < c.min) || (c.max !== null && a.measured > c.max)) : a.ok === false)

export function Inspect({ inspection: i, onClose, onDone }: { inspection: Inspection; onClose: () => void; onDone: () => void }) {
  const { t, num, named, items } = useApp()
  const [answers, setAnswers] = useState<Record<number, { measured: number | null; ok: boolean | null }>>(Object.fromEntries(i.checks.map(c => [c.id, { measured: null, ok: null }])))
  const [rejected, setRejected] = useState(0)
  const [lots, setLots] = useState<Record<number, number>>({})
  const [v, set] = useState({ action: i.source === 'Receipt' ? 'ReturnToSupplier' : 'Scrap', note: '', placeId: items.get(i.itemId)?.homePlaceId ?? null })
  const places = usePlaces()
  const total = i.lots.length > 0 ? Object.values(lots).reduce((a, b) => a + b, 0) : rejected
  const bad = i.checks.some(c => failed(c, answers[c.id]))
  const whole = items.get(i.itemId)?.wholeUnits ? 1 : 'any'
  const save = () => call('POST', `/inspections/${i.id}/finish`, {
    results: i.checks.map(c => ({ checkId: c.id, measured: answers[c.id].measured, ok: answers[c.id].ok === true })), rejected, rejectedLots: Object.entries(lots).filter(([, q]) => q > 0).map(([lotId, quantity]) => ({ lotId: Number(lotId), quantity })), ...v,
  })
  const single = i.lots.every(l => l.quantity === 1)
  return (
    <Dialog wide title={`${t('quality.check')}: ${i.number}`} onClose={onClose}>
      <p>{num(i.quantity)} × {named(items.get(i.itemId))}, {i.reference}</p>
      <Form submit={t('quality.finish')} onSubmit={async () => { await save(); onDone() }}>
        <div className="full">{i.checks.length === 0 ? <p className="muted">{t('quality.noChecks')}</p> :
          <Table head={[t('quality.what'), t('quality.limits'), t('quality.result'), '']}>
            {i.checks.map(c => {
              const measured = c.min !== null || c.max !== null
              const a = answers[c.id]
              return (
                <tr key={c.id} className="entry"><td><b>{named(c)}</b></td><td>{measured && `${c.min === null ? '…' : num(c.min, 4)} – ${c.max === null ? '…' : num(c.max, 4)} ${c.unit}`}</td>
                  <td>{measured ? <input type="number" step="any" required aria-label={named(c)} value={a.measured ?? ''} onChange={e => setAnswers({ ...answers, [c.id]: { ...a, measured: e.target.value === '' ? null : Number(e.target.value) } })} />
                    : <select required aria-label={named(c)} value={a.ok === null ? '' : String(a.ok)} onChange={e => setAnswers({ ...answers, [c.id]: { ...a, ok: e.target.value === '' ? null : e.target.value === 'true' } })}><option value="" /><option value="true">{t('quality.ok')}</option><option value="false">{t('quality.notOk')}</option></select>}</td>
                  <td>{failed(c, a) && <span className="tag bad">{t('quality.notOk')}</span>}</td></tr>)
            })}
          </Table>}</div>
        {i.lots.length === 0 ? <Field label={t('quality.rejected')}><NumberInput value={rejected} max={i.quantity} step={whole} onChange={setRejected} /></Field>
          : <fieldset><legend>{t(single ? 'quality.rejectSerials' : 'quality.rejectLots')}</legend><div className={single ? 'checks' : 'fields'}>{i.lots.map(l => single
            ? <label key={l.lotId} className="check"><input type="checkbox" checked={!!lots[l.lotId]} onChange={e => setLots({ ...lots, [l.lotId]: e.target.checked ? 1 : 0 })} />{l.number}</label>
            : <Field key={l.lotId} label={`${l.number}${l.supplierNumber && ` (${l.supplierNumber})`}`} hint={t('quality.of', { n: num(l.quantity) })}><NumberInput value={lots[l.lotId] ?? 0} max={l.quantity} step={whole} onChange={q => setLots({ ...lots, [l.lotId]: q })} /></Field>)}</div></fieldset>}
        <Fields value={v} set={set} fields={[
          { key: 'action', label: t('quality.action'), options: (i.source === 'Receipt' ? ['ReturnToSupplier', 'Scrap'] : ['Scrap']).map(a => [a, t(`quality.action.${a}` as Text)]), when: () => total > 0 },
          { key: 'placeId', label: t('places.putOn'), optional: true, options: places.options(t('places.usual')), when: () => total < i.quantity },
          { key: 'note', label: t('money.note'), optional: total === 0 && !bad, hint: total === 0 && bad ? t('quality.whyAccept') : undefined }]} />
        <p className="full">{t('quality.summary', { n: num(i.quantity - total), m: num(total) })}</p>
      </Form>
    </Dialog>
  )
}

function Lots({ id }: { id: number }) {
  const { t, date, num, unit, items, lang } = useApp()
  const [search, setSearch] = useState('')
  const { data, error } = useData<Lot[]>(`/lots?search=${encodeURIComponent(search)}`)
  const [missing, setMissing] = useState('')
  const scan = async (code: string) => {
    const lot = (await call<Found[]>('GET', `/scan?code=${encodeURIComponent(code)}`)).find(f => f.kind === 'lot')
    setMissing(lot ? '' : code)
    if (lot) location.hash = `#/quality/lots/${lot.id}`
  }
  if (id) return <Trace id={id} />
  return (
    <>
      <h2>{t('lots.title')}</h2><p className="muted">{t('lots.hint')}</p>
      <div className="fields narrow"><ScanField label={t('scan.number')} onCode={scan} /></div>
      {missing && <p className="problem" role="alert">{t('lots.wrong', { n: missing })}</p>}
      <input className="search spaced" type="search" aria-label={t('lots.search')} placeholder={t('lots.search')} value={search} onChange={e => setSearch(e.target.value)} />
      {!data ? <Loading error={error} /> : <Table head={[t('lots.number'), t('product'), t('lots.supplierNumber'), t('lots.source'), '#' + t('items.onHand'), '']}>
        {data.map(l => <tr key={l.id}><td><b>{l.number}</b><small>{date(l.createdOn)}</small></td><td><ItemName id={l.itemId} /></td><td>{l.supplierNumber}</td><td>{l.source}</td><td className="n">{num(l.onHand)} {unit(items.get(l.itemId)?.stockUnit ?? '')}{l.onHold && <small className="late">{t('quality.onHold')}</small>}</td>
          <td className="n buttons"><a href={`#/quality/lots/${l.id}`}>{t('lots.trace')}</a><a href={`/api/labels.pdf?lotId=${l.id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a></td></tr>)}
      </Table>}
    </>
  )
}

function Trace({ id }: { id: number }) {
  const { t, items, named, date, lang } = useApp()
  const { data, error } = useData<{ lot: TraceNode; madeFrom: TraceNode[]; wentInto: TraceNode[] }>(`/lots/${id}/trace`)
  if (!data) return <Loading error={error} />
  return (
    <>
      <p><a href="#/quality/lots">← {t('lots.title')}</a></p>
      <div className="title"><h2 className="first">{data.lot.number}: {named(items.get(data.lot.itemId!))}</h2><a href={`/api/labels.pdf?lotId=${id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a></div>
      <dl><div><dt>{t('lots.source')}</dt><dd>{data.lot.source}</dd></div>{data.lot.party && <div><dt>{t('supplier')}</dt><dd>{data.lot.party}</dd></div>}{data.lot.supplierNumber && <div><dt>{t('lots.supplierNumber')}</dt><dd>{data.lot.supplierNumber}</dd></div>}<div><dt>{t('date')}</dt><dd>{date(data.lot.date!)}</dd></div></dl>
      <div className="two"><section><h3>{t('lots.madeFrom')}</h3>{data.madeFrom.length ? <Tree nodes={data.madeFrom} /> : <p className="muted">{t('lots.noParts')}</p>}</section>
        <section><h3>{t('lots.wentInto')}</h3>{data.wentInto.length ? <Tree nodes={data.wentInto} /> : <p className="muted">{t('lots.stillHere')}</p>}</section></div>
    </>
  )
}

function Tree({ nodes }: { nodes: TraceNode[] }) {
  const { t, items, named, num, date } = useApp()
  return (
    <ul className="trace">{nodes.map((n, i) => (
      <li key={i}><b>{n.lotId ? <a href={`#/quality/lots/${n.lotId}`}>{n.number}</a> : n.number}</b> {n.lotId || n.next.length > 0 ? named(items.get(n.itemId ?? 0)) : n.party ? <>{t('lots.shippedTo')} <b>{n.party}</b></> : named(items.get(n.itemId ?? 0))}{n.quantity !== null && `, ${num(n.quantity)}`}
        <small>{[n.lotId && n.party, n.supplierNumber, n.lotId && n.source, n.date && date(n.date)].filter(Boolean).join(' · ')}</small>
        {n.next.length > 0 && <Tree nodes={n.next} />}</li>))}</ul>
  )
}

interface Returnable { id: number; number: string; customer: string; itemId: number; deliveredOn: string; left: number; lots: { lotId: number; number: string; quantity: number }[] }

function Returns() {
  const { t, date, num, price, can, meta } = useApp()
  const { data, error, reload } = useData<CustomerReturn[]>('/returns')
  const [creating, setCreating] = useState(false)
  const [crediting, setCrediting] = useState<CustomerReturn>()
  if (!data) return <Loading error={error} />
  const done = () => { setCreating(false); setCrediting(undefined); reload() }
  return (
    <>
      <div className="title"><h2>{t('returns.title')}</h2>{can('ReceiveReturns') && <button className="primary" onClick={() => setCreating(true)}>{t('returns.new')}</button>}</div>
      <p className="muted">{t('returns.hint')}</p>
      <Table head={[t('returns.return'), t('order'), t('product'), '#' + t('quantity'), t('supply.reason'), t('quality.check'), t('returns.credit'), '']}>
        {data.map(r => <tr key={r.id}><td><b>{r.number}</b><small>{date(r.date)} · {r.createdBy}</small></td><td>{r.order}<small>{r.customer}</small></td><td><ItemName id={r.itemId} /></td><td className="n">{num(r.quantity)}</td><td>{r.reason}{r.customerDocument && <small>{r.customerDocument}</small>}</td>
          <td>{!r.check?.doneOn ? <span className="tag warn">{t('quality.onHold')}</span> : r.check.rejected > 0 ? <><span className="tag bad">{t('returns.scrapped', { n: num(r.check.rejected) })}</span><small>{r.check.note}</small></> : <span className="tag good">{t('returns.backInStock')}</span>}</td>
          <td>{r.credited ? <span className="tag good">{t('returns.credited')}</span> : t('returns.notCredited')}{r.credit && <small>{price(r.credit.amount)} {r.credit.currency}</small>}</td>
          <td className="n">{can('ManageMoney') && !r.credited && r.invoice && <button onClick={() => setCrediting(r)}>{t('returns.giveCredit')}</button>}</td></tr>)}
      </Table>
      {creating && <NewReturn onClose={() => setCreating(false)} onDone={done} />}
      {crediting && <RecordForm title={`${t('returns.giveCredit')}: ${crediting.number}`} start={{ amount: crediting.invoice!.share, date: meta.today, reference: crediting.customerDocument }} onClose={() => setCrediting(undefined)} onDone={done} save={v => call('POST', `/money/returns/${crediting.id}/credit`, v)}
        fields={[{ key: 'amount', label: `${t('money.amount')} (${crediting.invoice!.currency})`, type: 'number', step: 0.01, hint: t('returns.amountHint', { n: crediting.invoice!.number }) }, { key: 'date', label: t('date'), type: 'date', max: meta.today }, { key: 'reference', label: t('returns.invoiceNumber'), hint: t('returns.invoiceHint') }]} />}
    </>
  )
}

export function NewReturn({ orderId = 0, onClose, onDone }: { orderId?: number; onClose: () => void; onDone: (id: number) => unknown }) {
  const { t, items, named, num } = useApp()
  const { data, error } = useData<Returnable[]>('/returns/orders')
  const [v, set] = useState({ orderId, quantity: 1, reason: '', customerDocument: '' })
  const [lots, setLots] = useState<Record<number, number>>({})
  if (!data) return <Dialog title={t('returns.new')} onClose={onClose}><Loading error={error} /></Dialog>
  const order = data.find(o => o.id === v.orderId)
  const single = order?.lots.every(l => l.quantity === 1)
  const chosen = Object.entries(lots).filter(([, q]) => q > 0).map(([lotId, quantity]) => ({ lotId: Number(lotId), quantity }))
  const quantity = order?.lots.length ? chosen.reduce((s, l) => s + l.quantity, 0) : v.quantity
  return (
    <Dialog title={t('returns.new')} onClose={onClose}>
      <Form submit={t('returns.receive')} onSubmit={async () => { const made = await call<{ id: number }>('POST', '/returns', { ...v, quantity, lots: chosen }); await onDone(made.id) }}>
        <Fields value={v} set={x => { if (x.orderId !== v.orderId) setLots({}); set(x) }} fields={[
          { key: 'orderId', label: t('order'), options: data.map(o => [o.id, `${o.number} · ${o.customer} · ${named(items.get(o.itemId))}`]) },
          { key: 'quantity', label: t('quantity'), type: 'number', min: 1, max: order?.left, hint: order && t('returns.left', { n: num(order.left) }), when: () => !order?.lots.length }]} />
        {!!order?.lots.length && <fieldset><legend>{t(single ? 'returns.whichSerials' : 'returns.whichLots')}</legend><div className={single ? 'checks' : 'fields'}>{order.lots.map(l => single
          ? <label key={l.lotId} className="check"><input type="checkbox" checked={!!lots[l.lotId]} onChange={e => setLots({ ...lots, [l.lotId]: e.target.checked ? 1 : 0 })} />{l.number}</label>
          : <Field key={l.lotId} label={l.number} hint={t('quality.of', { n: num(l.quantity) })}><NumberInput value={lots[l.lotId] ?? 0} max={l.quantity} onChange={q => setLots({ ...lots, [l.lotId]: q })} /></Field>)}</div></fieldset>}
        <Fields value={v} set={set} fields={[{ key: 'reason', label: t('supply.reason') }, { key: 'customerDocument', label: t('returns.document'), hint: t('returns.documentHint'), optional: true }]} />
      </Form>
    </Dialog>
  )
}

/** The list of checks on a stock card. */
export function Checks({ itemId, checks, onChange }: { itemId: number; checks: QualityCheck[]; onChange: () => void }) {
  const { t, named, num, can } = useApp()
  const [editing, setEditing] = useState<Omit<QualityCheck, 'id' | 'min' | 'max'> & { id?: number; min: string; max: string }>()
  const action = useAction()
  const edit = can('EditProducts') || can('InspectGoods')
  const limit = (s: string) => (s === '' ? null : Number(s.replace(',', '.')))
  return (
    <>
      <div className="title"><h2>{t('quality.list')}</h2>{edit && <button onClick={() => setEditing({ sequence: (checks.at(-1)?.sequence ?? 0) + 10, name: '', nameEn: '', unit: '', min: '', max: '' })}>{t('quality.addCheck')}</button>}</div>
      {action.problem}
      <Table head={['#' + t('items.stepNumber'), t('quality.what'), '#' + t('quality.min'), '#' + t('quality.max'), t('unit'), '']}>
        {checks.map(c => <tr key={c.id}><td className="n">{c.sequence}</td><td>{named(c)}</td><td className="n">{c.min !== null && num(c.min, 4)}</td><td className="n">{c.max !== null && num(c.max, 4)}</td><td>{c.unit}</td>
          <td className="n buttons">{edit && <><button onClick={() => setEditing({ ...c, min: String(c.min ?? ''), max: String(c.max ?? '') })}>{t('edit')}</button><button disabled={action.busy} onClick={() => action.run(async () => { await call('DELETE', `/checks/${c.id}`); onChange() })}>{t('delete')}</button></>}</td></tr>)}
      </Table>
      {editing && <RecordForm title={editing.id ? named(editing) : t('quality.addCheck')} start={editing} onClose={() => setEditing(undefined)} onDone={() => { setEditing(undefined); onChange() }}
        save={v => { const body = { ...v, min: limit(v.min), max: limit(v.max) }; return editing.id ? call('PUT', `/checks/${editing.id}`, body) : call('POST', `/items/${itemId}/checks`, body) }}
        fields={[{ key: 'sequence', label: t('items.stepNumber'), type: 'number', step: 1 }, { key: 'name', label: t('name') }, { key: 'nameEn', label: t('nameEn'), optional: true }, { key: 'min', label: t('quality.min'), optional: true, hint: t('quality.limitsHint') }, { key: 'max', label: t('quality.max'), optional: true }, { key: 'unit', label: t('quality.unit'), optional: true }]} />}
    </>
  )
}
