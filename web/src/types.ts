export type Id = number
export type Terms = 'EXW' | 'FCA' | 'FOB' | 'CFR' | 'CPT' | 'CIF' | 'CIP' | 'DAP' | 'DPU' | 'DDP'
export type Mode = 'Road' | 'Sea' | 'Air'
export const allTerms: Terms[] = ['EXW', 'FCA', 'FOB', 'CFR', 'CPT', 'CIF', 'CIP', 'DAP', 'DPU', 'DDP']

export interface Me { id: Id; name: string; role: string; permissions: string[] }
export interface Department { id: Id; code: string; name: string; nameEn: string; type: 'Production' | 'Support' | 'Management' }
export interface Line { id: Id; code: string; name: string; nameEn: string; workCenterId: Id; stations: number; active: boolean; hoursPerDay: number; shiftIds: Id[]; days: { date: string; hours: number; note: string }[] }
export interface WorkCenter { id: Id; code: string; name: string; nameEn: string; departmentId: Id; lines: Line[] }
export interface Shift { id: Id; name: string; nameEn: string; start: string; end: string; breakMinutes: number; extraPayPct: number; active: boolean; hours: number }
export interface Employee { id: Id; code: string; name: string; departmentId: Id; active: boolean }
export interface Route { id: Id; mode: Mode; terms: Terms; transitDays: number; customsDays: number; currency: string; originCharges: number; freightPerKg: number; forwardingFee: number; insurancePct: number; customsFeeTry: number }
export interface Supplier { id: Id; code: string; name: string; city: string; country: string; email: string; active: boolean; paymentDays: number; routes: Route[] }
export interface CustomerRef { id: Id; code: string; name: string; country: string; countryCode: string; active: boolean; paymentDays: number; currency: string }
/** Without a customer it is the general list. */
export interface SalesPrice { id: Id; itemId: Id; customerId: Id | null; customer: string | null; minQuantity: number; price: number; currency: string; validFrom: string; validTo: string | null }
export interface Place { id: Id; code: string; active: boolean }
export interface Warehouse { id: Id; code: string; name: string; nameEn: string; active: boolean; places: Place[] }
export interface Meta { warehouses: Warehouse[]; today: string; departments: Department[]; workCenters: WorkCenter[]; employees: Employee[]; suppliers: Supplier[]; customers: CustomerRef[]; shifts: Shift[]; units: string[]; currencies: string[]; rates: Record<string, number>; company: string }
export interface Item {
  id: Id; code: string; name: string; nameEn: string; type: 'Make' | 'Buy'; departmentId: Id | null; stockUnit: string; wholeUnits: boolean
  purchaseUnit: string; purchaseToStock: number; safetyStock: number; hasPicture: boolean; onHand: number
  weightKg: number; inboundDays: number; jobLotSize: number; vatPct: number; customsCode: string; active: boolean
  tracking: 'None' | 'Lot' | 'Serial'; inspect: boolean; barcode: string; onHold: number; homePlaceId: Id | null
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
export interface PlannedJob { reference: string; itemId: Id; itemCode: string; quantity: number; start: string; finish: string; openJobId: Id | null; waitingFor: string | null; stages: { lineId: Id | null; from: string; to: string }[]; pegs: Peg[]; partsReady: string; lastPartId: Id | null }
export interface PlannedPurchase { reference: string; itemId: Id; itemCode: string; quantity: number; orderDate: string; available: string; urgent: boolean; pegs: Peg[] }
export interface ShipmentUse { shipmentId: Id; daysEarly: number; unassigned: number }
export interface CapacityDay { date: string; working: boolean; plannedHours: number; availableHours: number }
export interface CapacityWeek { weekStart: string; plannedHours: number; availableHours: number; saturdayHours: number; advice: 'Fits' | 'WorkSaturday' | 'SaturdayNotEnough' }
export interface CapacityLoad { workCenterId: Id; lineId: Id; days: CapacityDay[]; weeks: CapacityWeek[] }
export interface StockProjection { itemId: Id; itemCode: string; onHand: number; safetyStock: number; weeks: { weekStart: string; in: number; out: number; closing: number }[] }
export interface Plan { date: string; orders: OrderPlan[]; jobs: PlannedJob[]; purchases: PlannedPurchase[]; shipments: ShipmentUse[]; capacity: CapacityLoad[]; stock: StockProjection[] }
export type SchedulePlan = Pick<Plan, 'date' | 'orders' | 'jobs' | 'capacity'>
export interface PlanResponse { plan: Plan; warehouseValue: { weeks: { weekStart: string; valueTry: number }[]; missing: string[] } | null }
export interface Impact {
  orders: { before: OrderPlan; after: OrderPlan }[]
  jobs: { itemCode: string; orderNumber: string; oldStart: string; newStart: string; oldFinish: string; newFinish: string }[]
  marginBefore: number | null; marginAfter: number | null
}
export interface BomNode { bomLineId: Id | null; itemId: Id; code: string; name: string; nameEn: string; type: 'Make' | 'Buy'; unit: string; quantityPerParent: number; scrapPct: number; quantity: number; cost: Cost | null; components: BomNode[] }
export interface PriceTier { id: Id; minQuantity: number; price: number; currency: string; validFrom: string; validTo: string | null }
export interface SupplierPart { id: Id; supplierId: Id; supplierItemCode: string; leadTimeDays: number; minOrderQty: number; lotSize: number; dutyPct: number; importVatPct: number; preferred: boolean; preferredRouteId: Id; prices: PriceTier[] | null }
export interface Card {
  checks: QualityCheck[]
  places: { placeId: Id; quantity: number; lots: number }[]
  movements: { placeId: Id; lot: string | null; quantity: number; reason: string; reference: string; createdBy: string; at: string }[]
  steps: Step[]
  usedIn: { parentId: Id; quantity: number }[]
  suppliers: SupplierPart[]
}
export interface Step { id: Id; sequence: number; name: string; nameEn: string; workCenterId: Id | null; setupHours: number; runHoursPerUnit: number; subcontractPriceTry: number | null; subcontractDays: number; supplierId: Id | null }
export interface BomVersion {
  id: Id; number: number; validFrom: string; lastDay: string | null; note: string; createdBy: string; createdAt: string; current: boolean; canChange: boolean; jobs: { number: string; status: string; quantity: number; plannedStart: string }[]
  changes: { componentId: Id; oldQuantity: number | null; newQuantity: number | null; oldScrap: number | null; newScrap: number | null }[]
}
export interface Option {
  supplierPartId: Id; routeId: Id; supplierCode: string; supplierName: string; mode: Mode; terms: Terms; totalDays: number; orderQuantity: number
  arrivalIfOrderedToday: string; onTime: boolean; landed: { unitPrice: number; currency: string; cost: Cost; importVat: number } | null; unitCostTry: number | null; problem: string | null; inPlan: boolean
}
export interface Shipment {
  id: Id; reference: string; quantity: number; receivedQuantity: number; etd: string | null; confirmedEta: string; eta: string; arrivedOn: string | null; cancelledOn: string | null
  changes: { oldEta: string; newEta: string; reason: string; changedBy: string; changedAt: string }[]
}
export interface Purchase {
  id: Id; number: string; supplierName: string; email: string; mode: Mode; terms: Terms; orderDate: string
  lines: { itemId: Id; supplierItemCode: string; quantity: number; unitPrice: number | null; currency: string; boughtFor: string; shipments: Shipment[] }[]
}
export interface Job {
  id: Id; number: string; itemId: Id; departmentId: Id; quantity: number; plannedStart: string; plannedFinish: string; madeFor: string
  status: 'Released' | 'Completed' | 'Cancelled'; completedQuantity: number; completedOn: string | null; hours: number; partsTaken: boolean; bomVersionId: Id | null; bomVersion: number | null
  steps: { id: Id; sequence: number; name: string; nameEn: string; workCenterId: Id | null; lineId: Id | null; supplierId: Id | null; goodQuantity: number | null; doneOn: string | null; doneBy: string }[]
}
export interface JobReasons { materialPrice: number; materialUse: number; labourHours: number; pay: number; machine: number; subcontract: number; overhead: number; scrap: number; total: number }
export interface JobCostSide { material: number; labour: number; machine: number; subcontract: number; overhead: number; hours: number; total: number; employees: { employeeId: Id; hours: number; costTry: number }[] }

export interface Charge { code: string; name: string; quantity: number; unit: string; unitPrice: number; vatPct: number }
export interface Order {
  id: Id; number: string; customerId: Id; customer: string; country: string; itemId: Id; quantity: number; orderDate: string; requestedDate: string; promisedDate: string; deliveredQuantity: number; deliveredOn: string | null; cancelledOn: string | null
  deliveries: { number: string; quantity: number; issuedAt: string }[]
  terms: Terms; unitPrice: number | null; currency: string; deliveryDays: number; penaltyPctPerDay: number; penaltyCapPct: number; originCharges: number; freight: number; insurance: number; importDutyPct: number; importFees: number
  quote: string | null; cancellations: { id: Id; date: string; quantity: number; reason: string; createdBy: string; charges: Charge[] | null; invoiced: boolean }[]
}
export interface Customer extends CustomerRef {
  taxNumber: string; taxOffice: string; street: string; district: string; city: string; postalCode: string; email: string; eInvoiceUser: boolean; eInvoiceAlias: string; eDespatchAlias: string
}
export interface QuoteBody {
  customerId: Id; validUntil: string; currency: string; deliveryDate: string; deliveryDays: number; terms: Terms; originCharges: number; freight: number; insurance: number; importDutyPct: number; importFees: number; note: string
  lines: { itemId: Id; quantity: number; unitPrice: number }[]
}
export interface Quote extends QuoteBody { id: Id; number: string; customer: string; email: string; status: 'Draft' | 'Sent' | 'Accepted' | 'Declined'; date: string; createdBy: string; orders: string[] }
export type DocumentStatus = 'Ready' | 'Sending' | 'Sent' | 'Accepted' | 'Rejected' | 'Failed' | 'Cancelled'
export interface EDocuments {
  connected: boolean
  toInvoice: { orderId: Id; cancellationId: Id | null; despatchId: Id | null; despatch: string | null; number: string; customer: string; countryCode: string; paymentDays: number; date: string; currency: string; net: number; lastDay: string; late: boolean }[] | null
  invoices: { id: Id; number: string; kind: string; order: string; customer: string; issuedAt: string; currency: string; net: number; vat: number; total: number; dueDate: string | null; status: DocumentStatus; statusNote: string; forCancellation: boolean }[] | null
  despatches: { id: Id; number: string; order: string; customer: string; issuedAt: string; leavesAt: string; plate: string; carrierName: string; status: DocumentStatus; statusNote: string; invoiced: boolean; itemId: Id; quantity: number; orderQuantity: number }[]
}
export interface BillBody { number: string; customerId: Id | null; supplierId: Id | null; purchaseOrderId: Id | null; subcontractId: Id | null; date: string; dueDate: string; currency: string; net: number; vat: number; note: string }
export interface MoneyDocument extends BillBody { kind: 'Invoice' | 'Bill'; id: Id; total: number; open: number; daysLate: number; order: string }
export interface Payment {
  id: Id; number: string; incoming: boolean; customerId: Id | null; supplierId: Id | null; party: string; date: string; amount: number; currency: string; method: string; reference: string; note: string; createdBy: string
  cancelledOn: string | null; cancelReason: string; free: number; uses: { id: Id; kind: string; document: string; amount: number; taken: number }[]
}
interface MoneySide { open: number; overdue: number; next7Days: number }
export interface MoneyState {
  customers: MoneySide; suppliers: MoneySide; documents: MoneyDocument[]; payments: Payment[]; rates: Record<string, number>; missingRates: string[]
  accounts: { customerId: Id | null; supplierId: Id | null; currency: string; balance: number; open: number; overdue: number; advance: number; longestLate: number }[]
  forecast: { weekStart: string; in: number; out: number }[]
  toBill: { purchaseOrderId: Id | null; subcontractId: Id | null; number: string; supplierId: Id; supplier: string; paymentDays: number; currency: string; net: number }[]
}
export interface Lot { id: Id; number: string; supplierNumber: string; itemId: Id; source: string; createdOn: string; onHand: number; onHold: boolean }
export interface QualityCheck { id: Id; sequence: number; name: string; nameEn: string; unit: string; min: number | null; max: number | null }
export interface Inspection {
  id: Id; number: string; itemId: Id; source: 'Receipt' | 'Job' | 'Return'; reference: string; quantity: number; rejected: number; action: 'Scrap' | 'ReturnToSupplier' | null; note: string; createdOn: string; doneOn: string | null; doneBy: string
  lots: { lotId: Id; number: string; supplierNumber: string; quantity: number; rejected: number }[]
  results: (Omit<QualityCheck, 'sequence'> & { measured: number | null; ok: boolean })[]; checks: QualityCheck[]
}
export interface CustomerReturn {
  id: Id; number: string; order: string; customer: string; itemId: Id; quantity: number; reason: string; customerDocument: string; date: string; createdBy: string; credited: boolean
  check: { number: string; doneOn: string | null; rejected: number; note: string } | null; credit: { number: string; amount: number; currency: string } | null; invoice: { number: string; currency: string; share: number } | null
}
export interface TraceNode { lotId: Id | null; number: string; supplierNumber: string; itemId: Id | null; source: string; party: string; date: string | null; quantity: number | null; next: TraceNode[] }
export interface Found { kind: 'lot' | 'item' | 'job' | 'shipment' | 'order' | 'inspection' | 'subcontract'; id: Id; number: string; itemId: Id; quantity: number; open?: boolean }
export interface Machine { id: Id; code: string; name: string; nameEn: string; lineId: Id; maker: string; serialNumber: string; active: boolean }
export interface MaintenancePlan { id: Id; machineId: Id; name: string; nameEn: string; everyDays: number; everyHours: number; hours: number; firstDue: string; lastDone: string | null; active: boolean; runHours: number; nextDue: string | null }
export interface MaintenanceJob {
  id: Id; number: string; machineId: Id; planId: Id | null; breakdown: boolean; description: string; date: string; hours: number; status: 'Open' | 'Done' | 'Cancelled'; doneOn: string | null; doneBy: string; actualHours: number; note: string; createdBy: string
  costTry: number | null; parts: { itemId: Id; quantity: number }[]
}
export interface MaintenanceState {
  machines: Machine[]; plans: MaintenancePlan[]; jobs: MaintenanceJob[]; year: { breakdowns: number; breakdownHours: number; plannedHours: number; costTry: number | null }
  work: { machineId: Id; lineId: Id; jobId: Id | null; planId: Id | null; name: string; nameEn: string; date: string; hours: number }[]
}
export interface Contact { id: Id; customerId: Id; name: string; title: string; email: string; phone: string; note: string; active: boolean }
export interface CrmActivity {
  id: Id; customerId: Id; customer: string; kind: 'Call' | 'Meeting' | 'Email' | 'Note' | 'Task'; contactId: Id | null; contact: string | null; date: string; text: string; createdBy: string
  dueOn: string | null; assigneeId: Id | null; assignee: string | null; doneOn: string | null; doneBy: string
}
export type TicketStatus = 'Open' | 'Waiting' | 'Closed'
export interface Ticket {
  id: Id; number: string; customerId: Id; customer: string; contactId: Id | null; contact: string | null; kind: 'Complaint' | 'Request' | 'Question'; priority: 'Low' | 'Normal' | 'High'; status: TicketStatus; subject: string; description: string
  assigneeId: Id | null; assignee: string | null; dueOn: string | null; orderId: Id | null; order: string | null; itemId: Id | null; lotId: Id | null; lotNumber: string | null; returnId: Id | null; return: string | null
  createdOn: string; createdBy: string; closedOn: string | null; resolution: string; comments: { id: Id; text: string; createdBy: string; at: string }[]
}
export interface CrmCustomer { id: Id; code: string; name: string; city: string; country: string; active: boolean; contact: string | null; lastContact: string | null; openOrders: number }
export interface CrmState { people: { id: Id; name: string }[]; tickets: Ticket[]; tasks: CrmActivity[]; customers: CrmCustomer[]; year: { closed: number; days: number | null; complaints: number } }
export interface LedgerAccount { id: Id; code: string; name: string; nameEn: string; active: boolean }
/** Amount in TRY: debit is positive, credit negative. */
export interface Posting { account: string; amount: number; currency: string; currencyAmount: number; customerId: Id | null; supplierId: Id | null }
export interface AccountingState {
  booksStart: string | null; booksClosedUntil: string | null; accounts: LedgerAccount[]
  proposals: { source: string; kind: string; date: string; text: string; problem: string | null; billId: Id | null; lines: Posting[]; replaces: string | null }[]
}
export interface Closing { month: string; end: string; entries: { kind: string; date: string; lines: Posting[] }[]; missingCosts: string[]; unbilled: string[]; noWages: boolean; blocked: string | null }
export interface JournalEntry { id: Id; number: string; date: string; documentDate: string; kind: string; text: string; createdBy: string; canReverse: boolean; lines: (Omit<Posting, 'account'> & { accountId: Id })[] }
export interface Balance { accountId: Id; opening: number; debit: number; credit: number }
export interface StockSpot { itemId: Id; placeId: Id; lotId: Id | null; lot: string | null; quantity: number }
export interface Transfer { number: string; itemId: Id; at: string; by: string; quantity: number; from: Id; to: Id }
export interface CountHead { id: Id; number: string; warehouseId: Id; startedOn: string; finishedOn: string | null; cancelledOn: string | null; createdBy: string; finishedBy: string }
export interface CountSummary extends CountHead { lines: number; counted: number; different: number }
export interface CountSheet extends CountHead { lines: { id: Id; itemId: Id; placeId: Id; place: string; lotId: Id | null; lot: string | null; expected: number; counted: number | null; countedBy: string }[] }
export interface Subcontract {
  id: Id; number: string; jobStepId: Id; jobId: Id; job: string; itemId: Id; step: string; stepEn: string; supplierId: Id; supplierName: string; quantity: number; goodQuantity: number; scrapQuantity: number; out: number
  unitPrice: number | null; currency: string; sentOn: string; dueOn: string; closedOn: string | null; cancelledOn: string | null; note: string; createdBy: string; receipts: { date: string; good: number; scrap: number; receivedBy: string }[]
}
export interface ReadyStep { jobStepId: Id; id: Id; number: string; itemId: Id; step: string; stepEn: string; supplierId: Id | null; unitPrice: number | null; subcontractDays: number; plannedStart: string; quantity: number; takesParts: boolean; bomVersionId: Id | null }
export interface Offer {
  id: Id; supplierId: Id; supplierName: string; routeId: Id; mode: Mode; terms: Terms; currency: string; leadTimeDays: number; validUntil: string | null; expired: boolean; note: string; total: number | null
  cost: { goodsTry: number; landedTry: number; arrival: string; unlisted: Id[] } | null; lines: { itemId: Id; quantity: number; unitPrice: number | null }[]
}
export type RequestStatus = 'Open' | 'Waiting' | 'Approved' | 'Ordered' | 'Cancelled'
export interface PurchaseRequest {
  id: Id; number: string; status: RequestStatus; createdOn: string; neededBy: string | null; reason: string; createdBy: string; offerId: Id | null; purchaseOrder: string | null; canDecide: boolean; offers: Offer[]
  lines: { itemId: Id; quantity: number; for: Peg[] }[]; decisions: { kind: 'Submitted' | 'Approved' | 'Rejected'; at: string; by: string; amountTry: number | null; note: string }[]
}
export interface RequestState { requests: PurchaseRequest[]; limit: number | null; approvalFromTry: number | null }
export interface ForecastState { months: string[]; leadDays: number; items: { itemId: Id; sold: boolean; averagePerMonth: number; months: { month: string; quantity: number; ordered: number }[] }[] }
