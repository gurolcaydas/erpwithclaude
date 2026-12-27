import { useState } from 'react'
import { call, useData } from '../api'
import { useApp } from '../app'
import { LotPicker } from '../scan'
import type { BomNode, Lot, ReadyStep, Subcontract } from '../types'
import { addDays, Confirm, Dialog, Fields, Form, ItemName, Loading, RecordForm, Table } from '../ui'

export function SubcontractPage() {
  const { t, meta, date, num, price, can, lang, named, items, reloadItems } = useApp()
  const { data, error, reload } = useData<{ orders: Subcontract[]; ready: ReadyStep[] }>('/subcontracts')
  const [sending, setSending] = useState<ReadyStep>()
  const [receiving, setReceiving] = useState<Subcontract>()
  const [editing, setEditing] = useState<Subcontract>()
  const [cancelling, setCancelling] = useState<Subcontract>()
  if (!data) return <Loading error={error} />
  const manage = can('ManageSubcontracting')
  const step = (x: { step: string; stepEn: string }) => named({ name: x.step, nameEn: x.stepEn })
  const close = () => { setSending(undefined); setReceiving(undefined); setEditing(undefined); setCancelling(undefined) }
  const done = () => { close(); reload(); reloadItems() }
  const out = data.orders.filter(o => o.out > 0).sort((a, b) => a.dueOn.localeCompare(b.dueOn))
  const closed = data.orders.filter(o => o.out === 0)
  const each = (o: Subcontract) => (o.unitPrice === null ? '' : `${price(o.unitPrice)} ${o.currency}`)
  const slip = (o: Subcontract) => <a href={`/api/subcontracts/${o.id}/document.pdf?lang=${lang}`} target="_blank" rel="noreferrer">{t('subcontract.slip')}</a>
  return (
    <>
      <div className="title"><h1>{t('nav.subcontract')}</h1></div>
      <p className="muted">{t('subcontract.hint')}</p>
      <h2>{t('subcontract.ready')}</h2>
      <Table head={[t('job'), t('product'), t('subcontract.work'), t('supplier'), '#' + t('subcontract.toSend'), t('start'), '']}>
        {data.ready.map(r => <tr key={r.jobStepId}><td><b>{r.number}</b></td><td><ItemName id={r.itemId} /></td><td>{step(r)}<small>{r.subcontractDays} {t('days')}</small></td><td>{meta.suppliers.find(s => s.id === r.supplierId)?.name ?? '–'}</td><td className="n">{num(r.quantity)}</td><td>{date(r.plannedStart)}</td>
          <td className="n">{manage && <button className="primary" onClick={() => setSending(r)}>{t('subcontract.send')}</button>}</td></tr>)}
      </Table>
      <h2>{t('subcontract.out')}</h2>
      <Table head={[t('order'), t('product'), t('supplier'), '#' + t('subcontract.sent'), '#' + t('subcontract.there'), t('subcontract.due'), '#' + t('subcontract.price'), '']}>
        {out.map(o => <tr key={o.id}><td><b>{o.number}</b><small>{o.job} · {step(o)}</small></td><td><ItemName id={o.itemId} /></td><td>{o.supplierName}<small>{o.note}</small></td><td className="n">{num(o.quantity)}<small>{date(o.sentOn)}</small></td>
          <td className="n"><b>{num(o.out)}</b></td><td>{date(o.dueOn)}{o.dueOn < meta.today && <small className="late">{t('subcontract.late')}</small>}</td><td className="n">{each(o)}</td>
          <td className="n"><div className="buttons wrap">{slip(o)}{manage && <button onClick={() => setEditing(o)}>{t('edit')}</button>}{manage && o.receipts.length === 0 && <button onClick={() => setCancelling(o)}>{t('subcontract.cancel')}</button>}{(manage || can('ReceiveGoods')) && <button className="primary" onClick={() => setReceiving(o)}>{t('subcontract.receive')}</button>}</div></td></tr>)}
      </Table>
      <h2>{t('subcontract.closed')}</h2>
      <Table head={[t('order'), t('product'), t('supplier'), '#' + t('subcontract.sent'), '#' + t('subcontract.good'), '#' + t('subcontract.scrap'), '#' + t('subcontract.price'), '']}>
        {closed.map(o => <tr key={o.id}><td><b>{o.number}</b><small>{o.job} · {step(o)}</small></td><td><ItemName id={o.itemId} /></td><td>{o.supplierName}</td><td className="n">{num(o.quantity)}</td><td className="n">{num(o.goodQuantity)}</td><td className="n">{o.scrapQuantity > 0 ? <b className="late">{num(o.scrapQuantity)}</b> : 0}</td><td className="n">{each(o)}</td>
          <td className="n">{o.cancelledOn ? <span className="tag">{t('subcontract.cancelled')}</span> : <small>{o.closedOn && date(o.closedOn)}</small>} {slip(o)}</td></tr>)}
      </Table>
      {sending && <Send step={sending} onClose={close} onDone={done} />}
      {receiving && <ReturnWork order={receiving} onClose={close} onDone={done} />}
      {editing && <RecordForm title={editing.number} start={{ unitPrice: editing.unitPrice ?? 0, dueOn: editing.dueOn, note: editing.note }} onClose={close} onDone={done} save={v => call('PUT', `/subcontracts/${editing.id}`, v)}
        fields={[{ key: 'dueOn', label: t('subcontract.due'), type: 'date', from: editing.sentOn }, { key: 'unitPrice', label: `${t('subcontract.price')} (${editing.currency})`, type: 'number', step: 0.01, when: () => editing.receipts.length === 0 }, { key: 'note', label: t('money.note'), optional: true }]} />}
      {cancelling && <Confirm title={cancelling.number} text={t('subcontract.cancelText', { n: num(cancelling.quantity), i: named(items.get(cancelling.itemId)) })} submit={t('subcontract.cancel')} run={() => call('POST', `/subcontracts/${cancelling.id}/cancel`)} onClose={close} onDone={done} />}
    </>
  )
}

function Send({ step, onClose, onDone }: { step: ReadyStep; onClose: () => void; onDone: () => void }) {
  const { t, meta, items, named, num } = useApp()
  const [v, set] = useState({ supplierId: step.supplierId ?? 0, quantity: step.quantity, unitPrice: step.unitPrice ?? 0, currency: 'TRY', dueOn: addDays(meta.today, step.subcontractDays), note: '' })
  const [lots, setLots] = useState<Lot[]>([])
  // The parts leave the stock now when nobody has worked on the job yet.
  const { data: tree } = useData<{ tree: BomNode }>(step.takesParts ? `/items/${step.itemId}/bom${step.bomVersionId ? `?versionId=${step.bomVersionId}` : ''}` : null)
  const tracked = (tree?.tree.components ?? []).map(c => c.itemId).filter(id => items.get(id)?.tracking !== 'None')
  return (
    <Dialog title={t('subcontract.sendOf', { n: step.number })} onClose={onClose}>
      <p>{num(step.quantity)} × {named(items.get(step.itemId))}: {named({ name: step.step, nameEn: step.stepEn })}</p>
      {step.takesParts && <p className="muted">{t('subcontract.takesParts')}</p>}
      <Form submit={t('subcontract.send')} onSubmit={async () => { await call('POST', '/subcontracts', { jobStepId: step.jobStepId, ...v, lots: lots.map(l => l.id) }); onDone() }}>
        <Fields value={v} set={set} fields={[
          { key: 'supplierId', label: t('supplier'), options: meta.suppliers.filter(s => s.active).map(s => [s.id, s.name]) }, { key: 'quantity', label: t('quantity'), type: 'number', max: step.quantity, step: items.get(step.itemId)?.wholeUnits ? 1 : undefined },
          { key: 'unitPrice', label: t('subcontract.price'), type: 'number', step: 0.01 }, { key: 'currency', label: t('currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) },
          { key: 'dueOn', label: t('subcontract.due'), type: 'date', from: meta.today }, { key: 'note', label: t('money.note'), optional: true },
        ]} />
        {tracked.length > 0 && <LotPicker itemIds={tracked} value={lots} onChange={setLots} />}
      </Form>
    </Dialog>
  )
}

export function ReturnWork({ order, onClose, onDone }: { order: Subcontract; onClose: () => void; onDone: () => void }) {
  const { t, items, named, num } = useApp()
  const step = items.get(order.itemId)?.wholeUnits ? 1 : undefined
  return (
    <RecordForm title={t('subcontract.receiveOf', { n: order.number })} submit={t('subcontract.receive')} start={{ good: order.out, scrap: 0 }} onClose={onClose} onDone={onDone} save={v => call('POST', `/subcontracts/${order.id}/receive`, v)}
      fields={[{ key: 'good', label: t('subcontract.good'), type: 'number', max: order.out, step }, { key: 'scrap', label: t('subcontract.scrap'), type: 'number', max: order.out, step, hint: t('subcontract.scrapHint') }]}>
      <p>{t('subcontract.thereNow', { n: num(order.out), i: named(items.get(order.itemId)), s: order.supplierName })}</p>
    </RecordForm>
  )
}
