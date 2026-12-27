import { useMemo } from 'react'
import { useApp } from './app'

/** Names of shelves, and the shelves to choose from. The warehouse is named only when there is more than one. */
export function usePlaces() {
  const { t, meta } = useApp()
  const all = useMemo(() => new Map(meta.warehouses.flatMap(w => w.places.map(p => [p.id, { ...p, warehouse: w }] as const))), [meta.warehouses])
  const several = meta.warehouses.length > 1
  const name = (id: number | null) => {
    const p = all.get(id ?? 0)
    if (!p) return ''
    return several ? `${p.warehouse.code} · ${p.code || t('places.noShelf')}` : p.code || t('places.noShelf')
  }
  const open = [...all.values()].filter(p => p.active && p.warehouse.active)
  const options = (empty?: string, warehouseId?: number): [number | null, string][] => [...(empty === undefined ? [] : [[null, empty] as [null, string]]), ...open.filter(p => !warehouseId || p.warehouse.id === warehouseId).map((p): [number, string] => [p.id, name(p.id)])]
  return { all, name, options }
}
