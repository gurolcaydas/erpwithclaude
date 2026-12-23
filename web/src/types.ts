export type Id = number
export type Terms = 'EXW' | 'FCA' | 'FOB' | 'CFR' | 'CPT' | 'CIF' | 'CIP' | 'DAP' | 'DPU' | 'DDP'
export type Mode = 'Road' | 'Sea' | 'Air'
export const allTerms: Terms[] = ['EXW', 'FCA', 'FOB', 'CFR', 'CPT', 'CIF', 'CIP', 'DAP', 'DPU', 'DDP']

export interface Me { name: string; role: string; permissions: string[] }
export interface Department { id: Id; code: string; name: string; nameEn: string }
export interface WorkCenter { id: Id; name: string; nameEn: string; departmentId: Id; hoursPerDay: number }
export interface Employee { id: Id; code: string; name: string; departmentId: Id }
export interface Route { id: Id; mode: Mode; terms: Terms; transitDays: number; customsDays: number }
export interface Supplier { id: Id; code: string; name: string; city: string; country: string; routes: Route[] }
export interface Meta { today: string; departments: Department[]; workCenters: WorkCenter[]; employees: Employee[]; suppliers: Supplier[]; currencies: string[]; company: string }
export interface Item {
  id: Id; code: string; name: string; nameEn: string; type: 'Make' | 'Buy'; departmentId: Id | null; stockUnit: string; wholeUnits: boolean
  purchaseUnit: string; purchaseToStock: number; safetyStock: number; hasPicture: boolean; onHand: number
}

export interface Cost { material: number; freight: number; duty: number; fees: number; labour: number; machine: number; subcontract: number; overhead: number; total: number }
export interface SellingCost { origin: number; freight: number; insurance: number; importDuty: number; importFees: number; total: number }
export interface Peg { orderNumber: string | null; quantity: number }
export interface OrderPlan {
  orderId: Id; number: string; customer: string; itemId: Id; itemCode: string; quantity: number; requestedDate: string; promisedDate: string; expectedDate: string
  daysLate: number; cause: { reason: string; reference: string; available: string; path: string[] } | null
  revenueTry: number | null; cost: Cost | null; sellingCost: SellingCost | null; latePenaltyTry: number | null; extraCostTry: number
  marginTry: number | null; marginPct: number | null; costProblem: string | null
}
export interface PlannedJob { reference: string; itemId: Id; itemCode: string; quantity: number; start: string; finish: string; openJobId: Id | null; waitingFor: string | null; pegs: Peg[] }
export interface PlannedPurchase { reference: string; itemId: Id; itemCode: string; quantity: number; orderDate: string; available: string; urgent: boolean; pegs: Peg[] }
export interface ShipmentUse { shipmentId: Id; daysEarly: number; unassigned: number }
export interface CapacityDay { date: string; working: boolean; plannedHours: number; availableHours: number }
export interface CapacityWeek { weekStart: string; plannedHours: number; availableHours: number; saturdayHours: number; advice: 'Fits' | 'WorkSaturday' | 'SaturdayNotEnough' }
export interface CapacityLoad { workCenterId: Id; days: CapacityDay[]; weeks: CapacityWeek[] }
export interface StockProjection { itemId: Id; itemCode: string; onHand: number; safetyStock: number; weeks: { weekStart: string; in: number; out: number; closing: number }[] }
export interface Plan { date: string; orders: OrderPlan[]; jobs: PlannedJob[]; purchases: PlannedPurchase[]; shipments: ShipmentUse[]; capacity: CapacityLoad[]; stock: StockProjection[] }
export interface PlanResponse { plan: Plan; warehouseValue: { weeks: { weekStart: string; valueTry: number }[]; missing: string[] } | null }
export interface Impact {
  orders: { before: OrderPlan; after: OrderPlan }[]
  jobs: { itemCode: string; orderNumber: string; oldStart: string; newStart: string; oldFinish: string; newFinish: string }[]
  marginBefore: number | null; marginAfter: number | null
}
export interface BomNode { bomLineId: Id | null; itemId: Id; code: string; name: string; nameEn: string; type: 'Make' | 'Buy'; unit: string; quantityPerParent: number; scrapPct: number; quantity: number; cost: Cost | null; components: BomNode[] }
export interface PriceTier { id: Id; minQuantity: number; price: number; currency: string; validFrom: string; validTo: string | null }
export interface SupplierPart { id: Id; supplierId: Id; supplierItemCode: string; leadTimeDays: number; minOrderQty: number; lotSize: number; dutyPct: number; preferred: boolean; preferredRouteId: Id; prices: PriceTier[] | null }
export interface Card {
  movements: { quantity: number; reason: string; reference: string; createdBy: string; at: string }[]
  usedIn: { parentId: Id; quantity: number }[]
  suppliers: SupplierPart[]
}
export interface Option {
  supplierPartId: Id; routeId: Id; supplierCode: string; supplierName: string; mode: Mode; terms: Terms; totalDays: number; orderQuantity: number
  arrivalIfOrderedToday: string; onTime: boolean; landed: { unitPrice: number; currency: string; cost: Cost; importVat: number } | null; unitCostTry: number | null; problem: string | null; inPlan: boolean
}
export interface Shipment {
  id: Id; reference: string; quantity: number; receivedQuantity: number; etd: string | null; confirmedEta: string; eta: string; arrivedOn: string | null
  changes: { oldEta: string; newEta: string; reason: string; changedBy: string; changedAt: string }[]
}
export interface Purchase {
  id: Id; number: string; supplierName: string; email: string; mode: Mode; terms: Terms; orderDate: string
  lines: { itemId: Id; supplierItemCode: string; quantity: number; unitPrice: number | null; currency: string; boughtFor: string; shipments: Shipment[] }[]
}
export interface Job {
  id: Id; number: string; itemId: Id; departmentId: Id; quantity: number; plannedStart: string; plannedFinish: string; madeFor: string
  status: 'Released' | 'Completed'; completedQuantity: number; completedOn: string | null; hours: number
}
export interface JobCostSide { material: number; labour: number; machine: number; subcontract: number; overhead: number; hours: number; total: number; employees: { employeeId: Id; hours: number; costTry: number }[] }
