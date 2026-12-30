import { useMutation, useQuery, useQueryClient, type UseQueryResult } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { api, ApiError, useApi, type Application, type DayStatus, type EmployeeRow, type LoanStatus, type Me, type RunState, type RequestStep, type RequestStatus, type RequisitionRow, type Stage } from './api';
import { useI18n } from './i18n';

export function useErrorText() {
  const { label, t } = useI18n();
  return (error: unknown) =>
    error instanceof ApiError ? label(`error.${error.code}`, error.message || t('error.unknown')) : t('error.unknown');
}

const Messages = createContext<(text: string) => void>(() => {});
export const useMessage = () => useContext(Messages);

export function MessageProvider({ children }: { children: ReactNode }) {
  const [message, setMessage] = useState<{ text: string }>();
  useEffect(() => {
    const timer = setTimeout(() => setMessage(undefined), 4000);
    return () => clearTimeout(timer);
  }, [message]);
  return (
    <Messages value={(text) => setMessage({ text })}>
      {children}
      <div className="toast" role="status">{message && <span>{message.text}</span>}</div>
    </Messages>
  );
}

/** Sends a change, then refreshes everything on screen. */
export function useSend<T, R>(send: (value: T) => Promise<R>, done?: (result: R, value: T) => void) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSuccess: async (result, value) => {
      await client.invalidateQueries();
      done?.(result, value);
    },
  });
}

/** Names come from the server in the chosen language, so a new language means asking again. */
export function useFreshNames() {
  const { language } = useI18n();
  const client = useQueryClient();
  const shown = useRef(language);
  useEffect(() => {
    if (shown.current !== language) client.invalidateQueries();
    shown.current = language;
  }, [language, client]);
}

export function ErrorNote({ error }: { error: unknown }) {
  const text = useErrorText();
  return error ? <p className="error" role="alert">{text(error)}</p> : null;
}

export function Loaded<T>({ query, children }: { query: UseQueryResult<T>; children: (data: T) => ReactNode }) {
  const { t } = useI18n();
  if (query.data !== undefined) return <>{children(query.data)}</>;
  if (query.error)
    return (
      <div className="empty">
        <ErrorNote error={query.error} />
        <button onClick={() => query.refetch()}>{t('retry')}</button>
      </div>
    );
  return <p className="empty">{t('loading')}</p>;
}

/** Whether the screen has room for a list with the opened entry beside it. */
export function useRoomy(width = 1200) {
  const [is, setIs] = useState(() => matchMedia(`(min-width: ${width}px)`).matches);
  useEffect(() => {
    const query = matchMedia(`(min-width: ${width}px)`);
    const change = () => setIs(query.matches);
    query.addEventListener('change', change);
    return () => query.removeEventListener('change', change);
  }, [width]);
  return is;
}

/** @param isInside A page shown beside its list, below the heading of that. */
export function Page({ title, note, mark, actions, isInside, children }: { title: string; note?: ReactNode; mark?: ReactNode; actions?: ReactNode; isInside?: boolean; children: ReactNode }) {
  useEffect(() => {
    if (!isInside) document.title = `${title} · HRMS`;
  }, [title, isInside]);
  return (
    <>
      <header className="page-head">
        <div className={mark ? 'marked-title' : undefined}>
          {mark}
          <div>{isInside ? <h2>{title}</h2> : <h1>{title}</h1>}{note && <p>{note}</p>}</div>
        </div>
        {actions && <div className="actions">{actions}</div>}
      </header>
      {children}
    </>
  );
}

export function Card({ title, children, actions }: { title?: string; children: ReactNode; actions?: ReactNode }) {
  return (
    <section className="card">
      {title && <div className="card-head"><h2>{title}</h2>{actions && <div className="actions">{actions}</div>}</div>}
      {children}
    </section>
  );
}

export function Tabs<T extends string>({ names, current, onChange }: { names: [T, string][]; current: T; onChange: (name: T) => void }) {
  return <div className="tabs">{names.map(([key, text]) => <button key={key} aria-current={key === current || undefined} onClick={() => onChange(key)}>{text}</button>)}</div>;
}

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="field"><span>{label}</span>{children}</label>;
}

export function Facts({ items }: { items: [string, ReactNode][] }) {
  return <dl className="facts">{items.map(([name, value]) => <div key={name}><dt>{name}</dt><dd>{value || '–'}</dd></div>)}</dl>;
}

type AnyStatus = RunState | LoanStatus | RequestStatus | DayStatus | RequestStep['state'] | RequisitionRow['state'] | Stage | NonNullable<Application['offer']>['state'];

const tones: Record<AnyStatus, string> = {
  Approved: 'good', Pending: 'wait', Active: 'wait', Returned: 'wait', Rejected: 'bad', Waiting: '', Skipped: '',
  Submitted: 'wait', Open: 'good', Closed: '', Accepted: 'good', Declined: 'bad', Cancelled: '',
  Applied: '', Screening: 'wait', Interview: 'wait', Offer: 'wait', Hired: 'good', Withdrawn: '',
  Draft: 'wait', Paid: 'good', Reversed: 'bad', Running: 'info',
  Upcoming: '', Working: 'wait', Present: 'good', Absent: 'bad', MissingPunch: 'wait', OnLeave: 'info', Holiday: '', WeeklyOff: '',
};

export function Status({ value }: { value: AnyStatus }) {
  const { t } = useI18n();
  return <span className={`status ${tones[value]}`}>{t(value)}</span>;
}

/** Writes amounts in the money of the company. */
export function useMoney() {
  const { money } = useI18n();
  const { data } = useApi<Me>('/me');
  return (value: number) => money(value, data?.currency ?? 'BDT');
}

export function Check({ name, value, on, disabled, required, onChange, children }: { name: string; value?: string; on?: boolean; onChange?: (on: boolean) => void; disabled?: boolean; required?: boolean; children: ReactNode }) {
  return <label className="check"><input type="checkbox" name={name} value={value} defaultChecked={on} disabled={disabled} required={required} onChange={onChange && ((e) => onChange(e.target.checked))} />{children}</label>;
}

/** Saves a form and says so. */
export function useSave<R>(send: (form: FormData) => Promise<R>, done?: (result: R) => void) {
  const { t } = useI18n();
  const message = useMessage();
  return useSend(send, (result) => { message(t('saved')); done?.(result); });
}

/** A window with a form. The caller shows it by rendering it. */
export function FormDialog({ title, submit, onSubmit, onClose, error, busy, isWide, children }: {
  isWide?: boolean; title: string; submit?: string; onSubmit: (form: FormData) => void; onClose: () => void; error: unknown; busy: boolean; children: ReactNode;
}) {
  const { t } = useI18n();
  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useId();
  useEffect(() => dialog.current!.showModal(), []);
  const send = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    onSubmit(new FormData(event.currentTarget));
  };
  return (
    <dialog ref={dialog} className={isWide ? 'broad' : undefined} aria-labelledby={heading} onCancel={(event) => {
      // A file field sends its own cancel when the same file is picked again. That must not close the dialog.
      if (event.target !== event.currentTarget) return;
      event.preventDefault();
      onClose();
    }}>
      <form onSubmit={send}>
        <h2 id={heading}>{title}</h2>
        <div className="form">{children}</div>
        <ErrorNote error={error} />
        <div className="actions end">
          <button type="button" onClick={onClose}>{t(submit ? 'cancel' : 'closePanel')}</button>
          {submit && <button className="primary" disabled={busy}>{submit}</button>}
        </div>
      </form>
    </dialog>
  );
}

/** A button that sends a file at once. */
export function Attach({ text, busy, onFile, accept = '.pdf,.docx,.txt,.jpg,.jpeg,.png' }: { text: string; busy: boolean; onFile: (file: File) => void; accept?: string }) {
  const { t } = useI18n();
  return <label className="button">{busy ? t('eng.sending') : text}<input type="file" hidden accept={accept} disabled={busy} onChange={(e) => { if (e.target.files?.[0]) onFile(e.target.files[0]); e.target.value = ''; }} /></label>;
}

export type Choice = { id: string; name: string; note?: string };

/** Every colleague by name, or only the employees this user may see. */
export async function findPeople(search: string, own: boolean): Promise<Choice[]> {
  const query = encodeURIComponent(search);
  if (own) {
    const page = await api.get<{ items: EmployeeRow[] }>(`/employees?pageSize=20&search=${query}`);
    return page.items.map((e) => ({ id: e.id, name: e.fullName, note: `${e.employeeNo} · ${e.position}` }));
  }
  const people = await api.get<{ id: string; fullName: string; position: string }[]>(`/directory?search=${query}`);
  return people.map((p) => ({ id: p.id, name: p.fullName, note: p.position }));
}

export function PersonPicker({ label, value, onChange, own = false, disabled = false }: {
  label: string; value: Choice | null; onChange: (value: Choice | null) => void; own?: boolean; disabled?: boolean;
}) {
  const { t } = useI18n();
  const id = useId();
  const [text, setText] = useState<string>();
  const [marked, setMarked] = useState(0);
  const typed = useDelayed(text ?? '');
  const open = text !== undefined;
  const { data = [], isFetched } = useQuery({
    queryKey: ['people', own, typed], queryFn: () => findPeople(typed, own), enabled: open,
  });
  const pick = (choice: Choice) => {
    onChange(choice);
    setText(undefined);
  };
  const keys: Record<string, () => void> = {
    ArrowDown: () => setMarked(Math.min(marked + 1, data.length - 1)),
    ArrowUp: () => setMarked(Math.max(marked - 1, 0)),
    Enter: () => data[marked] && pick(data[marked]),
    Escape: () => setText(undefined),
  };
  return (
    <div className="field picker">
      <label htmlFor={id}>{label}</label>
      <input
        id={id} role="combobox" aria-expanded={open} aria-controls={`${id}-list`} autoComplete="off" disabled={disabled}
        aria-activedescendant={open && data[marked] ? `${id}-${marked}` : undefined}
        placeholder={t('typeToSearch')} value={text ?? value?.name ?? ''}
        onFocus={() => setText('')} onBlur={() => setText(undefined)}
        onChange={(event) => { setText(event.target.value); setMarked(0); }}
        onKeyDown={(event) => {
          if (!open || !(event.key in keys)) return;
          event.preventDefault();
          event.stopPropagation();
          keys[event.key]();
        }}
      />
      {value && !open && !disabled && <button type="button" className="link" onClick={() => onChange(null)}>{t('remove')}</button>}
      {open && isFetched && (
        <ul id={`${id}-list`} role="listbox">
          {data.map((choice, index) => (
            <li key={choice.id} id={`${id}-${index}`} role="option" aria-selected={index === marked}
              // Before the field loses focus, which closes the list.
              onMouseDown={(event) => { event.preventDefault(); pick(choice); (document.activeElement as HTMLElement).blur(); }}>
              {choice.name}<small>{choice.note}</small>
            </li>
          ))}
          {data.length === 0 && <li className="none">{t('nobodyFound')}</li>}
        </ul>
      )}
    </div>
  );
}

export function useDelayed(value: string) {
  const [late, setLate] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setLate(value), 250);
    return () => clearTimeout(timer);
  }, [value]);
  return late;
}

/** Turns pages of a long table. */
export function Pager({ total, size, page, onChange }: { total: number; size: number; page: number; onChange: (page: number) => void }) {
  const { t, n } = useI18n();
  const pages = Math.max(1, Math.ceil(total / size));
  return pages === 1 ? null : (
    <div className="actions end">
      <button disabled={page <= 1} onClick={() => onChange(page - 1)}>{t('previous')}</button>
      <span>{t('pageOf', { page: n(page), pages: n(pages) })}</span>
      <button disabled={page >= pages} onClick={() => onChange(page + 1)}>{t('next')}</button>
    </div>
  );
}

/** Another day, as yyyy-mm-dd. */
export const addDays = (iso: string, days: number) => new Date(Date.parse(iso) + days * 86_400_000).toISOString().slice(0, 10);

/** Today where the user is, as yyyy-mm-dd. */
export const today = () => new Date().toLocaleDateString('sv-SE');

/** A new id. The browser's own function works only over https, and inside a company this runs over http too. */
export const newId = () => '10000000-1000-4000-8000-100000000000'.replace(/[018]/g, (c) => (Number(c) ^ (crypto.getRandomValues(new Uint8Array(1))[0] & (15 >> (Number(c) / 4)))).toString(16));

/** The tab that a link asks for, or the first one. */
export const startTab = <T extends string>(tabs: readonly T[]) => () => tabs.find((x) => x === new URLSearchParams(location.search).get('tab')) ?? tabs[0];
