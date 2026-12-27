import { useState } from 'react'
import { call } from '../api'
import { useApp } from '../app'
import { ScanField } from '../scan'
import type { Found, Inspection, Job, Order, Purchase, Shipment, Subcontract } from '../types'
import { ItemName } from '../ui'
import { Finish } from './Jobs'
import { Ship } from './Orders'
import { Inspect } from './Quality'
import { ReturnWork } from './Subcontract'
import { Receive } from './Supply'

type Open = { job: Job } | { shipment: Shipment; itemId: number } | { order: Order } | { inspection: Inspection } | { work: Subcontract }

/** One place for the warehouse and the line: scan a code and do the next step for it. */
export function ScanPage() {
  const { t, num, unit, items, can, dynamic, lang, reloadItems } = useApp()
  const [code, setCode] = useState('')
  const [found, setFound] = useState<Found[]>()
  const [open, setOpen] = useState<Open>()
  const find = async (value: string) => { setFound(await call<Found[]>('GET', `/scan?code=${encodeURIComponent(value)}`)); setCode(value) }
  const close = () => setOpen(undefined)
  const done = () => { close(); reloadItems(); find(code) }
  const one = async <T extends { id: number }>(path: string, id: number) => (await call<T[]>('GET', path)).find(x => x.id === id)!
  const act = async (f: Found) => {
    if (f.kind === 'job') setOpen({ job: await one<Job>('/jobs', f.id) })
    if (f.kind === 'order') setOpen({ order: await one<Order>('/orders', f.id) })
    if (f.kind === 'inspection') setOpen({ inspection: await one<Inspection>('/inspections', f.id) })
    if (f.kind === 'subcontract') setOpen({ work: (await call<{ orders: Subcontract[] }>('GET', '/subcontracts')).orders.find(x => x.id === f.id)! })
    if (f.kind === 'shipment') setOpen({ itemId: f.itemId, shipment: (await call<Purchase[]>('GET', '/purchases')).flatMap(p => p.lines).flatMap(l => l.shipments).find(s => s.id === f.id)! })
  }
  const actions = { job: ['ReportJobs', 'jobs.finishStep'], shipment: ['ReceiveGoods', 'supply.receive'], order: ['DeliverOrders', 'orders.deliver'], inspection: ['InspectGoods', 'quality.check'], subcontract: ['ReceiveGoods', 'subcontract.receive'] } as const
  return (
    <>
      <div className="title"><h1>{t('nav.scan')}</h1></div>
      <p className="muted">{t('scan.hint')}</p>
      <div className="narrow"><ScanField autoFocus label={t('scan.code')} onCode={find} /></div>
      {found && <h2>{t('scan.result', { n: code })}</h2>}
      {found?.length === 0 && <p className="problem" role="alert">{t('scan.nothing')}</p>}
      <ul className="found">{found?.map(f => {
        const action = f.kind in actions ? actions[f.kind as keyof typeof actions] : undefined
        return (
          <li key={f.kind + f.id}><small>{dynamic('scan.kind.' + f.kind)}</small><b>{f.number}</b><ItemName id={f.itemId} />
            <p>{t(f.kind === 'item' || f.kind === 'lot' ? 'items.onHand' : f.kind === 'shipment' || f.kind === 'subcontract' ? 'scan.toCome' : 'quantity')}: <b>{num(f.quantity)} {unit(items.get(f.itemId)?.stockUnit ?? '')}</b></p>
            <span className="buttons">{f.kind === 'lot' && <><a href={`#/quality/lots/${f.id}`}>{t('lots.trace')}</a><a href={`/api/labels.pdf?lotId=${f.id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a></>}
              {f.kind === 'item' && <><a href={`#/items/${f.id}`}>{t('scan.card')}</a><a href={`/api/labels.pdf?itemId=${f.id}&lang=${lang}`} target="_blank" rel="noreferrer">{t('labels.print')}</a></>}
              {action && (f.open ? can(action[0]) && <button className="primary" onClick={() => act(f)}>{t(action[1])}</button> : <span className="tag good">{t('scan.closed')}</span>)}</span></li>)
      })}</ul>
      {open && 'job' in open && <Finish job={open.job} onClose={close} onDone={done} />}
      {open && 'shipment' in open && <Receive shipment={open.shipment} itemId={open.itemId} onClose={close} onDone={done} />}
      {open && 'order' in open && <Ship order={open.order} onClose={close} onDone={done} />}
      {open && 'work' in open && <ReturnWork order={open.work} onClose={close} onDone={done} />}
      {open && 'inspection' in open && <Inspect inspection={open.inspection} onClose={close} onDone={done} />}
    </>
  )
}
