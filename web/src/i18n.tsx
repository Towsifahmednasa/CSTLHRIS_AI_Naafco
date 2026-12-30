import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import en, { type Messages } from './locales/en';

// To add a language: one file in locales/ and one line here. The first one is the default.
// Arabic (ar, ar-EG, rtl) and Hindi (hi, hi-IN) have files that are not finished and are switched off: add their lines to switch them on.
const languages: Record<'en' | 'bn', { name: string; locale: string; dir: 'ltr' | 'rtl'; load: () => Promise<{ default: Partial<Messages> }> }> = {
  en: { name: 'English', locale: 'en-GB', dir: 'ltr', load: () => Promise.resolve({ default: en }) },
  bn: { name: 'বাংলা', locale: 'bn-BD', dir: 'ltr', load: () => import('./locales/bn') },
};

export type Language = keyof typeof languages;
export const languageNames = Object.entries(languages).map(([code, l]) => ({ code: code as Language, name: l.name }));

function create(language: Language, messages: Messages) {
  const { locale } = languages[language];
  const number = new Intl.NumberFormat(locale);
  const day = new Intl.DateTimeFormat(locale, { dateStyle: 'long', timeZone: 'UTC' });
  const clock = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'UTC' });
  const weekday = new Intl.DateTimeFormat(locale, { weekday: 'short', day: 'numeric', timeZone: 'UTC' });
  const month = new Intl.DateTimeFormat(locale, { month: 'long', year: 'numeric', timeZone: 'UTC' });
  const monthShort = new Intl.DateTimeFormat(locale, { month: 'short', timeZone: 'UTC' });
  const moment = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' });
  const t = (key: keyof Messages, values: Record<string, string | number> = {}) =>
    ((values.n === 1 && messages[`${key}One` as keyof Messages]) || messages[key]).replace(/\{(\w+)\}/g, (_, name) => {
      const value = values[name];
      return typeof value === 'number' ? number.format(value) : value;
    });
  return {
    language,
    t,
    /** A text whose key comes from the server. Falls back when the customer has added their own. */
    label: (key: string, fallback: string) => (key in messages ? t(key as keyof Messages) : fallback),
    n: (value: number) => number.format(value),
    money: (value: number, currency: string) => new Intl.NumberFormat(locale, { style: 'currency', currency, maximumFractionDigits: 2, minimumFractionDigits: 0 }).format(value || 0), // -0 is shown as 0
    date: (iso: string) => day.format(new Date(iso + 'T00:00:00Z')),
    /** The time of day of a moment on the company's clock, or of a plain time such as 09:00. */
    clock: (value: string) => clock.format(new Date(`1970-01-01T${(value.split('T')[1] ?? value).slice(0, 5)}:00Z`)),
    weekday: (iso: string) => weekday.format(new Date(iso + 'T00:00:00Z')),
    month: (iso: string) => month.format(new Date(iso.slice(0, 7) + '-01T00:00:00Z')),
    monthShort: (iso: string) => monthShort.format(new Date(iso.slice(0, 7) + '-01T00:00:00Z')),
    /** What a request or a notice is about: a name, or a month such as 2026-11. */
    named: (name: string) => (/^\d{4}-\d{2}$/.test(name) ? month.format(new Date(name + '-01T00:00:00Z')) : name),
    time: (iso: string) => moment.format(new Date(iso)),
  };
}

type I18n = ReturnType<typeof create> & { setLanguage: (language: Language) => void };
const Context = createContext<I18n | null>(null);
const storageKey = 'chosenLanguage';

export function useI18n(): I18n {
  return useContext(Context)!;
}

export function I18nProvider({ children }: { children: ReactNode }) {
  const [language, setLanguage] = useState<Language>(() => {
    const saved = localStorage.getItem(storageKey);
    return saved && saved in languages ? (saved as Language) : 'en';
  });
  const [loaded, setLoaded] = useState<{ language: Language; messages: Messages }>();

  useEffect(() => {
    let current = true;
    languages[language].load().then((file) => {
      if (!current) return;
      document.documentElement.lang = language;
      document.documentElement.dir = languages[language].dir;
      setLoaded({ language, messages: { ...en, ...file.default } });
    });
    return () => {
      current = false;
    };
  }, [language]);

  const choose = (next: Language) => {
    localStorage.setItem(storageKey, next);
    setLanguage(next);
  };
  const value = useMemo(() => loaded && { ...create(loaded.language, loaded.messages), setLanguage: choose }, [loaded]);
  return value ? <Context value={value}>{children}</Context> : null;
}
