import { createContext, useContext } from 'react'
import { ApiError } from './api'
import en from './i18n/en.json'
import tr from './i18n/tr.json'
import type { Item, Me, Meta } from './types'

// To add a language: copy en.json, translate it, and list it here.
export const languages = { tr: { label: 'Türkçe', locale: 'tr-TR', texts: tr }, en: { label: 'English', locale: 'en-GB', texts: en } }
export type Lang = keyof typeof languages
export type Text = keyof typeof tr

export interface App { lang: Lang; me: Me; meta: Meta; items: Map<number, Item>; reloadItems: () => void; reloadMeta: () => Promise<void> }
export const AppContext = createContext<App>(null!)

export function translator(lang: Lang) {
  const { texts, locale } = languages[lang]
  const t = (key: Text, values?: Record<string, string | number>) => texts[key].replace(/\{(\w+)\}/g, (_, k) => String(values?.[k] ?? ''))
  return {
    t, lang,
    dynamic: (key: string) => (texts as Record<string, string>)[key] ?? key,
    num: (n: number, digits = 2) => n.toLocaleString(locale, { maximumFractionDigits: digits }),
    percent: (part: number, digits = 1) => part.toLocaleString(locale, { style: 'percent', maximumFractionDigits: digits }),
    price: (n: number) => n.toLocaleString(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 }),
    money: (n: number) => n.toLocaleString(locale, { maximumFractionDigits: 0 }),
    date: (d: string) => new Date(d + 'T00:00').toLocaleDateString(locale, { day: '2-digit', month: 'short', year: 'numeric' }),
    shortDate: (d: string) => new Date(d + 'T00:00').toLocaleDateString(locale, { day: '2-digit', month: 'short' }),
    dateTime: (d: string) => new Date(d).toLocaleString(locale, { dateStyle: 'medium', timeStyle: 'short' }),
    shortMonth: (d: string) => new Date(d + 'T00:00').toLocaleDateString(locale, { month: 'short', year: '2-digit' }),
    month: (d: Date) => d.toLocaleDateString(locale, { month: 'long', year: 'numeric' }),
    weekday: (d: Date) => d.toLocaleDateString(locale, { weekday: 'short' }),
    unit: (u: string) => (lang === 'en' && u === 'adet' ? 'pcs' : u),
    named: (x: { name: string; nameEn: string } | undefined) => (x ? (lang === 'tr' ? x.name : x.nameEn) : ''),
    error(e: unknown) {
      if (!(e instanceof ApiError)) return t('failed')
      const text = (texts as Record<string, string>)['error.' + e.code] ?? t('failed')
      return e.about ? `${text} (${e.about})` : text
    },
  }
}

export function useApp() {
  const app = useContext(AppContext)
  return { ...app, ...translator(app.lang), can: (permission: string) => app.me.permissions.includes(permission) }
}
