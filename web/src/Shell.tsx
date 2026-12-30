import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { pictureUrl, session, useApi, type EmployeePage, type Found, type Matters, type Me, type RequestRow } from './api';
import { groups, LanguageChoice, type Section } from './App';
import { useI18n } from './i18n';
import { Icon, iconOf } from './icons';
import { News } from './News';
import { typeNames } from './pages/Approvals';
import { useDelayed } from './ui';

/** Remembers a choice about the screen on this computer. */
export function useKept<T>(key: string, start: T): [T, (value: T) => void] {
  const [value, setValue] = useState<T>(() => {
    try { return (JSON.parse(localStorage.getItem(key) ?? 'null') as T | null) ?? start; } catch { return start; }
  });
  return [value, (next) => { setValue(next); localStorage.setItem(key, JSON.stringify(next)); }];
}

/** Two letters for a person without a picture. */
export function Initials({ name, large = false }: { name: string; large?: boolean }) {
  const words = name.trim().split(/\s+/);
  const first = (word: string) => [...new Intl.Segmenter().segment(word)][0]?.segment ?? '';
  return <span className={`avatar${large ? ' large' : ''}`} aria-hidden="true">{(first(words[0] ?? '') + (words.length > 1 ? first(words.at(-1)!) : '')).toUpperCase()}</span>;
}

/** Kept while the page is open, whatever else is asked for again. */
const faces = new Map<string, Promise<string | null>>();

/** The picture of a person, or the letters. The server gives a new photo a new id, so an old one is never shown again. */
export function Face({ id, name, photoId, large }: { id: string; name: string; photoId: string | null; large?: boolean }) {
  const photo = useQuery({ queryKey: ['photo', photoId], enabled: photoId !== null, staleTime: Infinity, queryFn: () => {
    if (!faces.has(photoId!)) faces.set(photoId!, pictureUrl(`/employees/${id}/photo`));
    return faces.get(photoId!)!;
  } });
  return photo.data ? <img className={`avatar${large ? ' large' : ''}`} src={photo.data} alt="" /> : <Initials name={name} large={large} />;
}

/** A list that opens under a button, and closes on Escape or when the focus goes elsewhere. */
function Popover({ label, button, children }: { label: string; button: ReactNode; children: (close: () => void) => ReactNode }) {
  const [open, setOpen] = useState(false);
  return (
    <div className="popover" onKeyDown={(e) => e.key === 'Escape' && setOpen(false)} onBlur={(e) => !e.currentTarget.contains(e.relatedTarget) && setOpen(false)}>
      <button className="plain" aria-label={label} aria-expanded={open} onClick={() => setOpen(!open)}>{button}</button>
      {open && <div tabIndex={-1}>{children(() => setOpen(false))}</div>}
    </div>
  );
}

export function Bar({ me, sections, asking, onAsk, onMenu }: { me: Me; sections: Section[]; asking: boolean; onAsk: () => void; onMenu: () => void }) {
  const { t } = useI18n();
  const mine = useQuery({ queryKey: ['my-photo', me.employmentId], enabled: me.employmentId !== null && !me.off.includes('employees'), staleTime: Infinity, retry: false, queryFn: () => pictureUrl(`/employees/${me.employmentId}/photo`) });
  const face = (large?: boolean) => mine.data ? <img className={`avatar${large ? ' large' : ''}`} src={mine.data} alt="" /> : <Initials name={me.displayName} large={large} />;
  return (
    <header className="bar">
      <button className="plain" aria-label={t('menu')} title={t('menu')} onClick={onMenu}><Icon name="menu" /></button>
      <Link to="/" className="brand"><b>HRMS</b><span>{me.company}</span></Link>
      <Search sections={sections} />
      <button className="plain" aria-label={t('assistant')} title={t('assistant')} aria-expanded={asking} onClick={onAsk}><Icon name="spark" /></button>
      <News />
      <LanguageChoice />
      <Popover label={t('yourMenu', { name: me.displayName })} button={<>{face()}<Icon name="down" size={16} /></>}>{(close) => (
        <>
          <p className="who">{face(true)}<span><b>{me.displayName}</b><small>{me.company}</small></span></p>
          {me.employmentId && sections.some((s) => s.path === '/employees') && <Link to={`/employees/${me.employmentId}`} onClick={close}><Icon name="people" />{t('myRecord')}</Link>}
          <Link to="/security" onClick={close}><Icon name="key" />{t('my.title')}</Link>
          <button className="link" onClick={session.end}><Icon name="change" />{t('signOut')}</button>
        </>
      )}</Popover>
    </header>
  );
}

const foundIcons = { Request: 'approvals', Policy: 'policies', Course: 'training', Article: 'helpdesk', Ticket: 'helpdesk' } as const;

/** Finds pages at once, then people, requests, policies, trainings and answers, as far as this person may open them. */
function Search({ sections }: { sections: Section[] }) {
  const { t, named, date } = useI18n();
  const navigate = useNavigate();
  const [text, setText] = useState('');
  const [marked, setMarked] = useState(0);
  const wanted = text.trim().toLowerCase();
  const people = sections.some((s) => s.path === '/employees');
  const found = wanted ? sections.filter((s) => `${t(s.text)} ${t(s.note)}`.toLowerCase().includes(wanted)).slice(0, 6).map((s) => ({ to: s.path, icon: iconOf(s.path), text: t(s.text), note: t(s.note) })) : [];
  const asked = useDelayed(text.trim());
  const inside = useApi<Found[]>(`/search?text=${encodeURIComponent(asked)}`, asked.length > 1);
  const persons = useApi<EmployeePage>(`/employees?pageSize=5&search=${encodeURIComponent(asked)}`, people && asked.length > 1);
  const isFresh = asked.length > 1 && asked === text.trim();
  const things = !isFresh ? [] : [
    ...(persons.data?.items ?? []).map((p) => ({ to: `/employees/${p.id}`, icon: 'people' as const, text: p.fullName, note: `${p.employeeNo} · ${p.position}` })),
    ...(inside.data ?? []).map((f) => ({ to: f.link, icon: foundIcons[f.kind], text: f.kind === 'Request' ? `${t(typeNames[f.title as keyof typeof typeNames])}: ${named(f.note ?? '')}` : f.title, note: [t(`found.${f.kind}`), f.kind !== 'Request' && f.note, f.on && date(f.on)].filter(Boolean).join(' · ') })),
  ];
  const rows = [...(people && wanted ? [{ to: `/employees?search=${encodeURIComponent(text.trim())}`, icon: 'people' as const, text: t('findPerson', { name: text.trim() }), note: '' }] : []), ...found, ...things];
  const go = (to?: string) => { if (to) { setText(''); setMarked(0); navigate(to); } };
  const at = Math.min(marked, rows.length - 1);
  return (
    <form role="search" className="popover" onSubmit={(event) => { event.preventDefault(); go(rows[at]?.to); }} onBlur={(e) => !e.currentTarget.contains(e.relatedTarget) && setMarked(-1)} onFocus={() => setMarked(Math.max(0, marked))}>
      <Icon name="search" size={18} />
      <input type="search" aria-label={t('searchAll')} placeholder={t('searchAll')} value={text} onChange={(e) => { setText(e.target.value); setMarked(0); }}
        onKeyDown={(e) => {
          if (e.key === 'Escape') setText('');
          if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
          e.preventDefault();
          setMarked(Math.max(0, Math.min(rows.length - 1, at + (e.key === 'ArrowDown' ? 1 : -1))));
        }} />
      {rows.length > 0 && marked >= 0 && (
        <div tabIndex={-1}>{rows.map((r, i) => <a key={`${i} ${r.to}`} href={r.to} className={i === at ? 'marked' : undefined} onClick={(e) => { e.preventDefault(); go(r.to); }}><Icon name={r.icon} /><span>{r.text}{r.note && <small>{r.note}</small>}</span></a>)}</div>
      )}
    </form>
  );
}

/** The menu: groups that fold, a box to find a page, and a narrow form with icons only. */
export function Menu({ sections, isNarrow, isOpen, onClose }: { sections: Section[]; isNarrow: boolean; isOpen: boolean; onClose: () => void }) {
  const { t, n } = useI18n();
  const { pathname } = useLocation();
  const [folded, setFolded] = useKept<string[]>('menuFolded', []);
  const [wanted, setWanted] = useState('');
  const inbox = useApi<RequestRow[]>('/approvals/inbox', true, 60);
  const matters = useApi<Matters>('/matters?days=7', true, 300);
  const waiting: Record<string, number> = { '/approvals': inbox.data?.length ?? 0, '/matters': matters.data?.late ?? 0 };
  const word = wanted.trim().toLowerCase();
  const fits = (s: Section) => !word || t(s.text).toLowerCase().includes(word);
  const box = useRef<HTMLElement>(null);
  useEffect(() => { onClose(); setWanted(''); }, [pathname]);
  useEffect(() => { box.current?.querySelector('.active')?.scrollIntoView({ block: 'nearest' }); }, [pathname]);
  const entry = (path: string, text: string) => (
    <NavLink key={path} to={path} end={path === '/'} title={isNarrow ? text : undefined}>
      <Icon name={iconOf(path)} /><span>{text}</span>{waiting[path] > 0 && <b className="count" aria-label={t('waitingN', { n: waiting[path] })}>{n(waiting[path])}</b>}
    </NavLink>
  );
  return (
    <>
      {isOpen && <div className="shade" onClick={onClose} />}
      <nav ref={box} aria-label={t('menu')} className={`${isNarrow ? 'narrow' : ''}${isOpen ? ' open' : ''}`} onKeyDown={(e) => e.key === 'Escape' && onClose()}>
        <input type="search" className="find" aria-label={t('findInMenu')} placeholder={t('findInMenu')} value={wanted} onChange={(e) => setWanted(e.target.value)} />
        {!word && entry('/', t('home'))}
        {groups.map((group) => {
          const list = sections.filter((s) => s.group === group && fits(s));
          if (list.length === 0) return null;
          const isFolded = !word && !isNarrow && folded.includes(group);
          return (
            <section key={group}>
              <button className="group-name" aria-expanded={!isFolded} onClick={() => setFolded(isFolded ? folded.filter((g) => g !== group) : [...folded, group])}><span>{t(group)}</span><Icon name="down" size={16} /></button>
              {!isFolded && list.map((s) => entry(s.path, t(s.text)))}
            </section>
          );
        })}
        {word && !sections.some(fits) && <p className="hint">{t('noPageFound')}</p>}
      </nav>
    </>
  );
}
