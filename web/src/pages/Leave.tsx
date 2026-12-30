import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type BalanceRow, type LeaveBalance, type LeaveKind, type LeavePayload, type LeaveRow, type Me } from '../api';
import { useI18n } from '../i18n';
import { MoreFolded, readMore } from '../more';
import { addDays, Card, ErrorNote, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useSend, type Choice } from '../ui';

const thisYear = () => Number(today().slice(0, 4));
const isHr = (me: Me) => me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead');

export function useDays() {
  const { t, language } = useI18n();
  const number = new Intl.NumberFormat(language === 'bn' ? 'bn-BD' : 'en-GB', { maximumFractionDigits: 2 });
  return (days: number) => t(days === 1 ? 'oneDay' : 'nDays', { n: number.format(days) });
}

export function Leave({ me, isPart, canAdjust }: { me: Me; isPart: boolean; canAdjust: boolean }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const names = [
    ...(me.employmentId ? [['mine', t('myLeave')]] : []), ['calendar', t('whoIsOff')], ...(isHr(me) || isPart || me.isManager ? [['balances', t('balances')]] : []),
  ] as ['mine' | 'calendar' | 'balances', string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? names[0][0];
  return (
    <Page title={t('leave')} note={t('leaveTile')}>
      <Tabs names={names} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'mine' ? <EmployeeLeave key={params.toString()} id={me.employmentId!} own canApply /> : tab === 'calendar' ? <Calendar /> : <Balances me={me} isPart={isPart} canAdjust={canAdjust} />}
    </Page>
  );
}

/** One person's leave: their own page, or the tab on an employee's page. */
export function EmployeeLeave({ id, own = false, canApply }: { id: string; own?: boolean; canApply: boolean }) {
  const { t, n } = useI18n();
  const [params, setParams] = useSearchParams();
  const [year, setYear] = useState(thisYear());
  const wish = own && params.has('type') ? params : null; // filled in by the assistant
  const [asking, setAsking] = useState(!!wish);
  const [encashing, setEncashing] = useState(false);
  const balances = useApi<LeaveBalance[]>(`/leave/balances?employmentId=${id}&year=${year}`);
  const rows = useApi<LeaveRow[]>(`/leave/requests?employmentId=${id}&from=${year}-01-01&to=${year}-12-31`);
  const types = useApi<LeaveKind[]>('/leave/types');
  const [lines, setLines] = useState<LeaveBalance>();
  const days = useDays();
  const close = () => {
    setAsking(false);
    if (wish) setParams({}, { replace: true });
  };
  return (
    <>
      <div className="page-head">
        <select className="year" aria-label={t('year')} value={year} onChange={(e) => setYear(Number(e.target.value))}>
          {[1, 0, -1, -2].map((x) => thisYear() + x).map((y) => <option key={y} value={y}>{n(y).replace(/[,٬]/g, '')}</option>)}
        </select>
        {canApply && (
          <div className="actions">
            {types.data?.some((x) => x.encashLimit > 0) && <button onClick={() => setEncashing(true)}>{t('askEncashment')}</button>}
            <button className="primary" onClick={() => setAsking(true)}>{t('askLeave')}</button>
          </div>
        )}
      </div>
      <Loaded query={balances}>{(list) => (
        <div className="kpis">
          {list.filter((b) => b.isLimited || b.taken > 0 || b.pending > 0).map((b) => (
            <Card key={b.leaveTypeId}>
              <span>{b.name}</span>
              <strong>{b.isLimited ? days(b.balance) : days(b.taken)}</strong>
              <span>{b.isLimited ? t('givenAndTaken', { given: days(b.given), taken: days(b.taken) }) : t('takenOnly')}{b.pending > 0 && ` · ${t('askedDays', { n: days(b.pending) })}`}</span>
              {b.isLimited && <button className="link" onClick={() => setLines(b)}>{t('howCounted')}</button>}
            </Card>
          ))}
        </div>
      )}</Loaded>
      <Card title={t('leaveRequests')}>
        <Loaded query={rows}>{(list) => <Rows rows={list} />}</Loaded>
      </Card>
      {asking && (
        <LeaveDialog employmentId={id} onClose={close} start={wish ? {
          leaveTypeId: wish.get('type')!, from: wish.get('from') ?? today(), to: wish.get('to') ?? today(), isHalfDay: wish.has('half'), reason: wish.get('reason') ?? '', documentId: null,
        } : undefined} />
      )}
      {encashing && <EncashDialog employmentId={id} onClose={() => setEncashing(false)} />}
      {lines && <Entries id={id} year={year} balance={lines} onClose={() => setLines(undefined)} />}
    </>
  );
}

/** The lines behind one balance. */
function Entries({ id, year, balance, onClose }: { id: string; year: number; balance: LeaveBalance; onClose: () => void }) {
  const { t, time } = useI18n();
  const days = useDays();
  const entries = useApi<{ id: string; kind: 'Entitlement' | 'CarryForward' | 'Adjustment' | 'Taken' | 'GivenBack' | 'Encashed'; days: number; at: string; note: string | null }[]>(
    `/leave/entries?employmentId=${id}&year=${year}&leaveTypeId=${balance.leaveTypeId}`);
  return (
    <FormDialog title={balance.name} onSubmit={onClose} onClose={onClose} error={null} busy={false}>
      <div className="wide">
        <Loaded query={entries}>{(list) => (
          <ul className="requests">
            {list.map((e) => <li key={e.id}><b>{t(`entry.${e.kind}`)}</b><span>{time(e.at)}{e.note && ` · ${e.note}`}</span><b className="status">{e.days > 0 ? '+' : '−'}{days(Math.abs(e.days))}</b></li>)}
            <li><b>{t('balance')}</b><b className="status good">{days(balance.balance)}</b></li>
          </ul>
        )}</Loaded>
      </div>
    </FormDialog>
  );
}

function Rows({ rows }: { rows: LeaveRow[] }) {
  const { t, date } = useI18n();
  const days = useDays();
  const message = useMessage();
  const [cancelling, setCancelling] = useState<LeaveRow>();
  const [returning, setReturning] = useState<LeaveRow>();
  const cancel = useSend((id: string) => api.post(`/leave/requests/${id}/cancel`, {}), () => { message(t('leaveCancelled')); setCancelling(undefined); });
  const back = useSend((backOn: string) => api.post(`/leave/requests/${returning!.id}/return`, { backOn }), () => { message(t('saved')); setReturning(undefined); });
  if (rows.length === 0) return <p className="empty">{t('noLeave')}</p>;
  return (
    <>
      <ul className="requests">
        {rows.map((r) => (
          <li key={r.id}>
            <b>{r.type}</b>
            <span>{date(r.from)}{r.to !== r.from && ` – ${date(r.to)}`} · {r.isHalfDay ? t('halfDay') : days(r.days)}{r.returnedOn && ` · ${t('backOnDay', { date: date(r.returnedOn) })}`}</span>
            {r.reason && <span>{r.reason}</span>}
            {r.hasDocument && r.reason !== null && <button className="link" onClick={() => download(`/leave/requests/${r.id}/document`, `${r.type} ${r.from}`)}>{t('document')}</button>}
            <Status value={r.status} />
            {r.canReturn && <button className="link" onClick={() => setReturning(r)}>{t('cameBackEarly')}</button>}
            {r.canCancel && <button className="link" onClick={() => setCancelling(r)}>{t('cancelLeave')}</button>}
          </li>
        ))}
      </ul>
      {cancelling && (
        <FormDialog title={t('cancelLeave')} submit={t('cancelLeave')} onClose={() => setCancelling(undefined)} error={cancel.error} busy={cancel.isPending} onSubmit={() => cancel.mutate(cancelling.id)}>
          <p className="wide">{t('cancelLeaveNote', { type: cancelling.type, date: date(cancelling.from) })}</p>
        </FormDialog>
      )}
      {returning && (
        <FormDialog title={t('cameBackEarly')} submit={t('save')} onClose={() => setReturning(undefined)} error={back.error} busy={back.isPending} onSubmit={(form) => back.mutate(String(form.get('backOn')))}>
          <Field label={t('firstDayBack')}><input name="backOn" type="date" required min={addDays(returning.from, 1)} max={returning.to < today() ? returning.to : today()} /></Field>
          <p className="wide hint">{t('cameBackNote')}</p>
        </FormDialog>
      )}
    </>
  );
}

type LeaveStart = Pick<LeavePayload, 'leaveTypeId' | 'from' | 'to' | 'isHalfDay' | 'reason' | 'documentId'>;

/** Asks for leave, and shows what it comes to while the days are chosen. With a leave that was sent back it sends that one again. */
export function LeaveDialog({ employmentId, start, leaveId, onClose }: { employmentId?: string; start?: LeaveStart & Pick<LeavePayload, 'more' | 'standIn'>; leaveId?: string; onClose: () => void }) {
  const { t } = useI18n();
  const days = useDays();
  const message = useMessage();
  const types = useApi<LeaveKind[]>('/leave/types');
  const [form, setForm] = useState<LeaveStart>(start ?? { leaveTypeId: '', from: today(), to: today(), isHalfDay: false, reason: '', documentId: null });
  const [file, setFile] = useState<File>();
  const [half, setHalf] = useState((start?.more?.half as string) ?? 'First');
  const [standIn, setStandIn] = useState<Choice | null>(start?.more?.standInId ? { id: start.more.standInId as string, name: start.standIn ?? '' } : null);
  const set = (part: Partial<LeaveStart>) => setForm({ ...form, ...part });
  const type = types.data?.find((x) => x.id === form.leaveTypeId);
  const body = { ...form, employmentId, isHalfDay: form.isHalfDay && form.from === form.to && !!type?.allowsHalfDay };
  const asked = useDelayed(JSON.stringify({ ...body, reason: 'x' }));
  const send = useSend(async (data: FormData) => {
    const more = { ...readMore('leaveMore', data), standInId: standIn?.id ?? null, half: body.isHalfDay ? half : null };
    let documentId = form.documentId;
    if (file) {
      const upload = new FormData();
      upload.set('file', file);
      documentId = (await api.post<{ id: string }>('/leave/documents', upload)).id;
    }
    return leaveId ? api.put(`/leave/requests/${leaveId}`, { ...body, more, documentId }) : api.post('/leave/requests', { ...body, more, documentId });
  }, () => { message(t('sent')); onClose(); });
  const check = useQuery({
    queryKey: ['leave-check', asked, leaveId], enabled: [form.leaveTypeId, form.from, form.to].every((x) => x && asked.includes(x)) && !send.isPending, retry: false,
    queryFn: () => api.post<{ days: number; balanceAfter: number | null; needsDocument: boolean; alsoAway: number; teamSize: number; isMany: boolean }>(`/leave/requests/check${leaveId ? `?except=${leaveId}` : ''}`, JSON.parse(asked)),
  });
  return (
    <FormDialog title={t('askLeave')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || !!check.error} onSubmit={(data) => send.mutate(data)}>
      <Field label={t('leaveType')}>
        <select required value={form.leaveTypeId} onChange={(e) => set({ leaveTypeId: e.target.value })}>
          <option value="">{t('choose')}</option>{types.data?.map((x) => <option key={x.id} value={x.id}>{x.name}{!x.isPaid && ` (${t('unpaid')})`}</option>)}
        </select>
      </Field>
      <span />
      <Field label={t('firstDay')}><input type="date" required value={form.from} onChange={(e) => set({ from: e.target.value, to: form.to < e.target.value ? e.target.value : form.to })} /></Field>
      <Field label={t('lastDayOff')}><input type="date" required min={form.from} value={form.to} onChange={(e) => set({ to: e.target.value })} /></Field>
      {type?.allowsHalfDay && form.from === form.to && <label className="check"><input type="checkbox" checked={form.isHalfDay} onChange={(e) => set({ isHalfDay: e.target.checked })} />{t('halfDay')}</label>}
      {body.isHalfDay && <Field label={t('leaveMore.half')}><select value={half} onChange={(e) => setHalf(e.target.value)}>{(['First', 'Second'] as const).map((h) => <option key={h} value={h}>{t(`leaveMore.half.${h}`)}</option>)}</select></Field>}
      <div className="wide"><Field label={t('reason')}><input required maxLength={500} value={form.reason} onChange={(e) => set({ reason: e.target.value })} /></Field></div>
      {(type?.documentAfterDays != null || check.data?.needsDocument) && (
        <div className="wide">
          <Field label={t(check.data?.needsDocument ? 'documentNeeded' : 'documentMaybe')}>
            <input type="file" accept=".pdf,.docx,.jpg,.jpeg,.png" required={check.data?.needsDocument && !form.documentId} onChange={(e) => setFile(e.target.files?.[0])} />
          </Field>
          <p className="hint">{t('leaveFileNote')}</p>
        </div>
      )}
      <div className="wide" aria-live="polite">
        <ErrorNote error={check.error} />
        {check.data && !check.error && (
          <p className="notice">
            {t('leaveComesTo', { days: days(check.data.days) })} {check.data.balanceAfter !== null && t('leaveLeaves', { days: days(check.data.balanceAfter) })}{' '}
            {check.data.alsoAway > 0 && t('alsoAway', { n: check.data.alsoAway })}{check.data.isMany && <b> {t('manyAway', { n: check.data.alsoAway + 1, all: check.data.teamSize })}</b>}
          </p>
        )}
      </div>
      <MoreFolded form="leaveMore" start={start?.more} title={t('leaveMore.title')}><PersonPicker label={t('leaveMore.standIn')} value={standIn} onChange={setStandIn} /></MoreFolded>
    </FormDialog>
  );
}

export function EncashDialog({ employmentId, start, requestId, onClose }: {
  employmentId: string; start?: { leaveTypeId: string; days: number; note: string | null }; requestId?: string; onClose: () => void;
}) {
  const { t } = useI18n();
  const message = useMessage();
  const types = useApi<LeaveKind[]>('/leave/types');
  const send = useSend((form: FormData) => {
    const body = { ...Object.fromEntries(form), days: Number(form.get('days')), employmentId };
    return requestId ? api.put(`/leave/encashments/${requestId}`, body) : api.post('/leave/encashments', body);
  }, () => { message(t('sent')); onClose(); });
  return (
    <Loaded query={types}>{(all) => (
      <FormDialog title={t('askEncashment')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
        <Field label={t('leaveType')}>
          <select name="leaveTypeId" required defaultValue={start?.leaveTypeId}>{all.filter((x) => x.encashLimit > 0).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select>
        </Field>
        <Field label={t('days')}><input name="days" type="number" min={0.5} step={0.5} required defaultValue={start?.days} /></Field>
        <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} defaultValue={start?.note ?? ''} /></Field></div>
        <p className="wide hint">{t('encashNote')}</p>
      </FormDialog>
    )}</Loaded>
  );
}

/** Who is off, day by day. Without the kind of leave, which can be private. */
function Calendar() {
  const { t, date, weekday, month: monthName } = useI18n();
  const [month, setMonth] = useState(today().slice(0, 7));
  const first = `${month}-01`;
  const dates = [...Array(31).keys()].map((x) => addDays(first, x)).filter((d) => d.startsWith(month));
  const rows = useApi<LeaveRow[]>(`/leave/requests?from=${first}&to=${dates.at(-1)}`);
  const setup = useApi<{ settings: { weeklyOff: string[] }; holidays: { date: string; name: string }[] }>('/time/setup');
  const holiday = (d: string) => setup.data?.holidays.find((h) => h.date === d)?.name;
  const isFree = (d: string) => !!holiday(d) || !!setup.data?.settings.weeklyOff.includes(new Date(d + 'T00:00:00Z').toLocaleDateString('en-US', { weekday: 'long', timeZone: 'UTC' }));
  return (
    <Card title={monthName(first)} actions={<input className="year" type="month" aria-label={t('month')} value={month} required onChange={(e) => e.target.value && setMonth(e.target.value)} />}>
      <Loaded query={rows}>{(all) => {
        const shown = all.filter((r) => r.status === 'Approved' || r.status === 'Pending' || r.status === 'Returned');
        const people = [...new Map(shown.map((r) => [r.employmentId, r.employee]))].sort((a, b) => a[1].localeCompare(b[1]));
        return people.length === 0 ? <p className="empty">{t('nobodyOff')}</p> : (
          <>
            <div className="scroll">
              <table className="grid month">
                <thead><tr><th>{t('name')}</th>{dates.map((d) => <th key={d} title={holiday(d) ?? date(d)} className={isFree(d) ? 'free' : undefined}>{weekday(d).split(' ').map((x) => <div key={x}>{x}</div>)}</th>)}</tr></thead>
                <tbody>
                  {people.map(([id, name]) => (
                    <tr key={id}>
                      <th>{name}</th>
                      {dates.map((d) => {
                        const leave = shown.find((r) => r.employmentId === id && r.from <= d && r.to >= d);
                        const text = leave && `${name}, ${date(d)}: ${t(leave.status === 'Approved' ? 'offWork' : 'askedFor')}`;
                        return <td key={d} title={text} aria-label={text} className={leave ? (leave.status === 'Approved' ? 'away' : 'asked') : isFree(d) ? 'free' : undefined}>{leave?.isHalfDay ? '½' : ''}</td>;
                      })}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="legend"><span><i className="away" />{t('offWork')}</span><span><i className="asked" />{t('askedFor')}</span><span><i className="free" />{t('freeDay')}</span></p>
          </>
        );
      }}</Loaded>
    </Card>
  );
}

function Balances({ me, isPart, canAdjust }: { me: Me; isPart: boolean; canAdjust: boolean }) {
  const { t, n } = useI18n();
  const message = useMessage();
  const canEdit = me.roles.includes('HrAdmin');
  const [year, setYear] = useState(thisYear());
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [adjusting, setAdjusting] = useState(false);
  const [applying, setApplying] = useState(false);
  const [person, setPerson] = useState<Choice | null>(null);
  const rows = useApi<{ total: number; pageSize: number; items: BalanceRow[] }>(`/leave/balances/all?year=${year}&page=${page}&search=${encodeURIComponent(useDelayed(search))}`);
  const types = useApi<LeaveKind[]>('/leave/types');
  const open = useSend(() => api.post<{ given: number; carried: number }>(`/leave/years/${year}`, {}), (r) => message(r.given + r.carried === 0 ? t('yearWasOpen') : t('yearOpened', { given: r.given, carried: r.carried })));
  const adjust = useSend((form: FormData) => api.post('/leave/adjustments', { ...Object.fromEntries(form), employmentId: person!.id, year, days: Number(form.get('days')) }), () => {
    message(t('saved'));
    setAdjusting(false);
  });
  const limited = types.data?.filter((x) => x.isLimited) ?? [];
  return (
    <>
      <div className="filters">
        <Field label={t('search')}><input type="search" value={search} placeholder={t('nameOrId')} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        <Field label={t('year')}><select value={year} onChange={(e) => setYear(Number(e.target.value))}>{[1, 0, -1].map((x) => <option key={x} value={thisYear() + x}>{n(thisYear() + x).replace(/[,٬]/g, '')}</option>)}</select></Field>
      </div>
      {(isHr(me) || isPart) && (
        <div className="actions bar-above">
          {canEdit && year >= thisYear() && <button disabled={open.isPending} onClick={() => open.mutate(undefined)}>{t('openYear')}</button>}
          {(canEdit || canAdjust) && <button onClick={() => { setPerson(null); setAdjusting(true); }}>{t('adjustBalance')}</button>}
          <button onClick={() => { setPerson(null); setApplying(true); }}>{t('leaveForSomebody')}</button>
          <button onClick={() => download(`/leave/balances.xlsx?year=${year}`, `leave-${year}.xlsx`)}>{t('excel')}</button>
        </div>
      )}
      <ErrorNote error={open.error} />
      <Card>
        <Loaded query={rows}>{(p) => p.items.length === 0 ? <p className="empty">{t('nobodyFound')}</p> : (
          <>
            <div className="scroll">
              <table>
                <thead><tr><th>{t('name')}</th><th>{t('department')}</th>{limited.map((x) => <th key={x.id} className="num">{x.name}</th>)}</tr></thead>
                <tbody>
                  {p.items.map((r) => (
                    <tr key={r.id}>
                      <td>{r.fullName}<br /><small>{r.employeeNo}</small></td><td>{r.department}</td>
                      {limited.map((x) => {
                        const b = r.balances.find((y) => y.leaveTypeId === x.id);
                        return <td key={x.id} className="num">{b ? <><b>{n(b.balance)}</b> / {n(b.given)}{b.pending > 0 && <><br /><small>{t('askedDays', { n: n(b.pending) })}</small></>}</> : '–'}</td>;
                      })}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="hint">{t('balancesNote')}</p>
            <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
          </>
        )}</Loaded>
      </Card>
      {adjusting && (
        <FormDialog title={t('adjustBalance')} submit={t('save')} onClose={() => setAdjusting(false)} error={adjust.error} busy={adjust.isPending || !person} onSubmit={(form) => adjust.mutate(form)}>
          <PersonPicker label={t('employee')} own value={person} onChange={setPerson} />
          <Field label={t('leaveType')}><select name="leaveTypeId" required>{limited.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
          <Field label={t('daysMoreOrLess')}><input name="days" type="number" step={0.5} min={-366} max={366} required /></Field>
          <Field label={t('reason')}><input name="note" required maxLength={200} /></Field>
        </FormDialog>
      )}
      {applying && !person && (
        <FormDialog title={t('leaveForSomebody')} onClose={() => setApplying(false)} error={null} busy={false} onSubmit={() => {}}>
          <div className="wide tall"><PersonPicker label={t('employee')} own value={person} onChange={setPerson} /></div>
        </FormDialog>
      )}
      {applying && person && <LeaveDialog employmentId={person.id} onClose={() => setApplying(false)} />}
    </>
  );
}
