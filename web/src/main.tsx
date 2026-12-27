import { StrictMode, useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { createRoot } from 'react-dom/client'
import { call } from './api'
import { AppContext, languages, translator, type Lang, type Text } from './app'
import { AccountingPage } from './pages/Accounting'
import { CalendarPage } from './pages/Calendar'
import { CostsPage } from './pages/Costs'
import { CrmPage } from './pages/Crm'
import { DashboardPage } from './pages/Dashboard'
import { DocumentsPage } from './pages/Documents'
import { ForecastPage } from './pages/Forecast'
import { ItemsPage } from './pages/Items'
import { JobsPage } from './pages/Jobs'
import { LogPage } from './pages/Log'
import { MaintenancePage } from './pages/Maintenance'
import { MoneyPage } from './pages/Money'
import { OrdersPage } from './pages/Orders'
import { PlacesPage } from './pages/Places'
import { QualityPage } from './pages/Quality'
import { QuotesPage } from './pages/Quotes'
import { RecordsPage } from './pages/Records'
import { ReportsPage } from './pages/Reports'
import { RequestsPage } from './pages/Requests'
import { ScanPage } from './pages/Scan'
import { SchedulePage } from './pages/Schedule'
import { SimulationPage } from './pages/Simulation'
import { SubcontractPage } from './pages/Subcontract'
import { SupplyPage } from './pages/Supply'
import { UsersPage } from './pages/Users'
import { WarehousePage } from './pages/Warehouse'
import type { Item, Me, Meta } from './types'
import { useHash } from './ui'
import './style.css'

const pages: { path: string; label: Text; page: () => React.ReactNode; needs?: string[] }[] = [
  { path: 'dashboard', label: 'nav.dashboard', page: DashboardPage },
  { path: 'orders', label: 'nav.orders', page: OrdersPage },
  { path: 'quotes', label: 'nav.quotes', page: QuotesPage, needs: ['CreateOrders'] },
  { path: 'simulation', label: 'nav.simulation', page: SimulationPage, needs: ['ViewCosts'] },
  { path: 'crm', label: 'nav.crm', page: CrmPage, needs: ['ManageCrm'] },
  { path: 'documents', label: 'nav.documents', page: DocumentsPage, needs: ['DeliverOrders', 'CreateInvoices', 'CreateOrders'] },
  { path: 'money', label: 'nav.money', page: MoneyPage, needs: ['ManageMoney'] },
  { path: 'accounting', label: 'nav.accounting', page: AccountingPage, needs: ['ManageAccounting'] },
  { path: 'jobs', label: 'nav.jobs', page: JobsPage },
  { path: 'schedule', label: 'nav.schedule', page: SchedulePage },
  { path: 'subcontract', label: 'nav.subcontract', page: SubcontractPage },
  { path: 'calendar', label: 'nav.calendar', page: CalendarPage },
  { path: 'maintenance', label: 'nav.maintenance', page: MaintenancePage },
  { path: 'supply', label: 'nav.supply', page: SupplyPage },
  { path: 'requests', label: 'nav.requests', page: RequestsPage },
  { path: 'forecast', label: 'nav.forecast', page: ForecastPage },
  { path: 'places', label: 'nav.places', page: PlacesPage },
  { path: 'warehouse', label: 'nav.warehouse', page: WarehousePage },
  { path: 'scan', label: 'nav.scan', page: ScanPage },
  { path: 'quality', label: 'nav.quality', page: QualityPage },
  { path: 'items', label: 'nav.items', page: ItemsPage },
  { path: 'costs', label: 'nav.costs', page: CostsPage, needs: ['ViewCosts', 'ManageCosts'] },
  { path: 'reports', label: 'nav.reports', page: ReportsPage, needs: ['ViewCosts'] },
  { path: 'records', label: 'nav.records', page: RecordsPage, needs: ['ManageCustomers', 'ManageSuppliers', 'EditCalendar', 'ManageRates', 'ViewPay', 'ManageCompany'] },
  { path: 'users', label: 'nav.users', page: UsersPage, needs: ['ManageUsers'] },
  { path: 'log', label: 'nav.log', page: LogPage, needs: ['ViewLog'] },
]

function LanguagePicker({ lang, setLang }: { lang: Lang; setLang: (l: Lang) => void }) {
  return (
    <select aria-label={translator(lang).t('language')} value={lang} onChange={e => setLang(e.target.value as Lang)}>
      {Object.entries(languages).map(([key, l]) => <option key={key} value={key}>{l.label}</option>)}
    </select>
  )
}

function SignIn({ lang, setLang, onDone }: { lang: Lang; setLang: (l: Lang) => void; onDone: (me: Me) => void }) {
  const { t, error } = translator(lang)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [problem, setProblem] = useState('')
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    try { onDone(await call<Me>('POST', '/login', { email, password })) } catch (x) { setProblem(error(x)) }
  }
  return (
    <main className="signin">
      <form onSubmit={submit}>
        <h1>ERP</h1>
        <label className="field"><span>{t('email')}</span><input type="email" autoComplete="username" required autoFocus value={email} onChange={e => setEmail(e.target.value)} /></label>
        <label className="field"><span>{t('password')}</span><input type="password" autoComplete="current-password" required value={password} onChange={e => setPassword(e.target.value)} /></label>
        {problem && <p className="problem" role="alert">{problem}</p>}
        <div className="actions"><LanguagePicker lang={lang} setLang={setLang} /><button className="primary">{t('signIn')}</button></div>
      </form>
    </main>
  )
}

function Root() {
  const [lang, setLangState] = useState<Lang>(() => (localStorage.getItem('lang') === 'en' ? 'en' : 'tr'))
  const [me, setMe] = useState<Me | null>()
  const [meta, setMeta] = useState<Meta>()
  const [items, setItems] = useState<Map<number, Item>>()
  const [path] = useHash()
  const { t, dynamic } = translator(lang)
  const setLang = (l: Lang) => { localStorage.setItem('lang', l); setLangState(l) }
  const reloadItems = useCallback(() => { call<Item[]>('GET', '/items').then(list => setItems(new Map(list.map(i => [i.id, i])))) }, [])

  useEffect(() => { document.documentElement.lang = lang }, [lang])
  useEffect(() => { window.scrollTo(0, 0) }, [path])
  useEffect(() => {
    call<Me>('GET', '/me').then(setMe, () => setMe(null))
    const out = () => setMe(null)
    window.addEventListener('signed-out', out)
    return () => window.removeEventListener('signed-out', out)
  }, [])
  const reloadMeta = useCallback(() => call<Meta>('GET', '/meta').then(setMeta), [])
  useEffect(() => { if (me) { reloadMeta(); reloadItems() } }, [me, reloadItems, reloadMeta])
  const app = useMemo(() => (me && meta && items ? { lang, me, meta, items, reloadItems, reloadMeta } : null), [lang, me, meta, items, reloadItems, reloadMeta])

  if (me === undefined) return null
  if (me === null) return <SignIn lang={lang} setLang={setLang} onDone={setMe} />
  if (!app) return <p className="muted pad">{t('loading')}…</p>
  const visible = pages.filter(p => !p.needs || p.needs.some(n => me.permissions.includes(n)))
  const current = visible.find(p => p.path === path) ?? visible[0]
  return (
    <AppContext value={app}>
      <nav className="side">
        <strong>{app.meta.company}</strong>
        <ul>{visible.map(p => <li key={p.path}><a href={`#/${p.path}`} aria-current={p === current ? 'page' : undefined}>{t(p.label)}</a></li>)}</ul>
        <footer>
          <span>{me.name}<small>{dynamic('role.' + me.role)}</small></span>
          <LanguagePicker lang={lang} setLang={setLang} />
          <button className="quiet" onClick={() => call('POST', '/logout').then(() => { location.hash = ''; setMe(null) })}>{t('signOut')}</button>
        </footer>
      </nav>
      <main key={me.role}><current.page /></main>
    </AppContext>
  )
}

createRoot(document.getElementById('root')!).render(<StrictMode><Root /></StrictMode>)
