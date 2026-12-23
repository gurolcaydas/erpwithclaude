import { useEffect, useState } from 'react'
import { call, useData } from './api'
import { useApp } from './app'
import type { SalesPrice } from './types'
import { addDays, ItemName, Loading, RecordForm, Table } from './ui'

/** An amount in TRY at today's rate, to compare prices in different currencies. */
export function useTry() {
  const { meta, price } = useApp()
  return (amount: number, currency: string) => (currency === 'TRY' || !meta.rates[currency] ? '' : `≈ ${price(amount * meta.rates[currency])} TRY`)
}

interface Found { price: number; own: boolean; minQuantity: number; listPrice: number; listCurrency: string; rate: number | null }

/**
 * Looks up the price list. It fills the price in until a person types one; after that it only shows what the list says.
 * `typed` starts true for a record that already has an agreed price.
 */
export function PriceHint({ itemId, customerId, quantity, currency, price: current, typed, onPrice }: { itemId: number; customerId: number; quantity: number; currency: string; price: number; typed: boolean; onPrice: (n: number) => void }) {
  const { t, price, num } = useApp()
  const [found, setFound] = useState<Found | null>()
  useEffect(() => {
    setFound(undefined)
    if (!itemId || !(quantity > 0)) return
    let live = true
    const wait = setTimeout(() => call<{ found: Found | null }>('GET', `/sales-prices/find?itemId=${itemId}&quantity=${quantity}&currency=${currency}${customerId ? `&customerId=${customerId}` : ''}`).then(r => { if (live) { setFound(r.found); if (r.found && !typed) onPrice(r.found.price) } }, () => {}), 250)
    return () => { live = false; clearTimeout(wait) }
    // onPrice changes on every render and must not start a new search.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [itemId, customerId, quantity, currency])
  const inTry = useTry()
  if (found === undefined) return null
  return <small className="hint">{current > 0 && inTry(current, currency)}{current > 0 && currency !== 'TRY' && ' · '}{found ? <>{t(found.own ? 'prices.own' : 'prices.general')}: {price(found.price)} {currency}
    {found.rate !== null && ` (${price(found.listPrice)} ${found.listCurrency} × ${num(found.rate, 4)})`}{found.price !== current && <button type="button" className="link" onClick={() => onPrice(found.price)}>{t('prices.use')}</button>}</> : t('prices.missing')}</small>
}

/** The sales price list of one item, or of all items. */
export function SalesPrices({ itemId }: { itemId?: number }) {
  const { t, meta, items, price, num, unit, date, can, named } = useApp()
  const { data, error, reload } = useData<SalesPrice[]>(`/sales-prices${itemId ? `?itemId=${itemId}` : ''}`)
  const [customer, setCustomer] = useState<number | null>(null)
  const [old, setOld] = useState(false)
  const [adding, setAdding] = useState<Omit<SalesPrice, 'id' | 'validTo' | 'customer'> & { lastDay: string | null }>()
  const [ending, setEnding] = useState<{ id: number; lastDay: string | null }>()
  const inTry = useTry()
  if (!data) return <Loading error={error} />
  const manage = can('ManageSalesPrices')
  const done = () => { setAdding(undefined); setEnding(undefined); reload() }
  const over = (p: SalesPrice) => !!p.validTo && p.validTo <= meta.today
  const list = data.filter(p => (customer === null || p.customerId === null || p.customerId === customer) && (old || !over(p)) && p.validTo !== p.validFrom)
  const customers = meta.customers.filter(c => c.active).map((c): [number, string] => [c.id, c.name])
  return (
    <>
      <div className="title"><h2>{t('prices.title')}</h2>{manage && <button className={itemId ? '' : 'primary'} onClick={() => setAdding({ itemId: itemId ?? 0, customerId: customer, minQuantity: 0, price: 0, currency: meta.customers.find(c => c.id === customer)?.currency ?? 'TRY', validFrom: meta.today, lastDay: null })}>{t('prices.new')}</button>}</div>
      <p className="muted">{t('prices.hint')}</p>
      {!itemId && <div className="filters"><label className="field"><span>{t('customer')}</span><select value={customer ?? ''} onChange={e => setCustomer(Number(e.target.value) || null)}><option value="">{t('all')}</option>{customers.map(([id, name]) => <option key={id} value={id}>{name}</option>)}</select></label>
        <label className="check"><input type="checkbox" checked={old} onChange={e => setOld(e.target.checked)} />{t('prices.showOld')}</label></div>}
      <Table head={[...(itemId ? [] : [t('product')]), t('prices.for'), '#' + t('items.minFor'), '#' + t('price'), t('prices.valid'), '']}>
        {list.map(p => <tr key={p.id} className={over(p) ? 'muted' : ''}>{!itemId && <td><ItemName id={p.itemId} /></td>}<td>{p.customer ?? <span className="muted">{t('prices.everyone')}</span>}</td>
          <td className="n">{p.minQuantity > 0 && `${num(p.minQuantity)} ${unit(items.get(p.itemId)?.stockUnit ?? '')}`}</td><td className="n"><b>{price(p.price)} {p.currency}</b><small>{inTry(p.price, p.currency)}</small></td>
          <td>{date(p.validFrom)} – {p.validTo ? date(addDays(p.validTo, -1)) : t('items.noEnd')}</td>
          <td className="n">{manage && !over(p) && <button onClick={() => setEnding({ id: p.id, lastDay: p.validTo && addDays(p.validTo, -1) })}>{t('items.changeEnd')}</button>}</td></tr>)}
      </Table>
      {adding && <RecordForm title={t('prices.new')} start={adding} onClose={() => setAdding(undefined)} onDone={done} save={v => call('POST', '/sales-prices', v)} fields={[
        { key: 'itemId', label: t('product'), options: [...items.values()].filter(i => i.active).map(i => [i.id, `${i.code} · ${named(i)}`]), when: () => !itemId },
        { key: 'customerId', label: t('prices.for'), optional: true, options: [[null, t('prices.everyone')], ...customers] },
        { key: 'price', label: t('price'), type: 'number' }, { key: 'currency', label: t('currency'), options: ['TRY', ...meta.currencies].map(c => [c, c]) }, { key: 'minQuantity', label: t('items.minFor'), type: 'number' },
        { key: 'validFrom', label: t('items.validFrom'), type: 'date' }, { key: 'lastDay', label: t('items.lastDay'), type: 'date', optional: true, hint: t('items.lastDayHint') }]} />}
      {ending && <RecordForm title={t('items.changeEnd')} start={ending} onClose={() => setEnding(undefined)} onDone={done} save={v => call('PUT', `/sales-prices/${v.id}`, { lastDay: v.lastDay })} fields={[{ key: 'lastDay', label: t('items.lastDay'), type: 'date', optional: true, hint: t('items.lastDayHint') }]} />}
    </>
  )
}
