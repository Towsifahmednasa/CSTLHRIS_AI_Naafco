import { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, download, fileUrl, useApi, type AttendanceDay, type AttendanceMonth, type DayRow, type DayStatus, type Me, type RegisterCode, type RegisterRow, type RosterRow, type SummaryRow, type TimeSetup, type WebPunch } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, Status, Tabs, today, useDelayed, useMessage, useSend } from '../ui';
import { useDays } from './Leave';
import { RosterCheck, Swaps } from './Swaps';

/** Minutes as hours and minutes. */
export function useDuration() {
  const { t } = useI18n();
  return (minutes: number) => (minutes < 60 ? t('minutesOnly', { m: minutes }) : t('hoursMinutes', { h: Math.floor(minutes / 60), m: minutes % 60 }));
}

export function AttendancePage({ me, isPart }: { me: Me; isPart: boolean }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const hr = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead');
  const names = [
    ...(me.employmentId ? [['mine', t('myAttendance')], ['swaps', t('swap.tab')]] : []),
    ...(hr || isPart || me.isManager ? [['day', t('oneDayAll')], ['exceptions', t('exceptions')], ['summary', t('monthTotals')], ['register', t('reg.tab')], ['roster', t('roster')]] : []),
    ...(hr ? [['month', t('closeMonth')]] : []),
  ] as ['mine' | 'swaps' | 'day' | 'exceptions' | 'summary' | 'register' | 'roster' | 'month', string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? names[0][0];
  return (
    <Page title={t('attendance')} note={t('attendanceNote')}>
      <Tabs names={names} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'mine' && <><Clock /><EmployeeAttendance id={me.employmentId!} canAsk start={params.get('month') ?? undefined} /></>}
      {tab === 'day' && <Board />}
      {tab === 'exceptions' && <Exceptions />}
      {tab === 'summary' && <Summary canExport={hr || isPart} />}
      {tab === 'register' && <Register canExport={hr || isPart} />}
      {tab === 'swaps' && <Swaps />}
      {tab === 'roster' && <Roster />}
      {tab === 'month' && <MonthEnd canEdit={me.roles.includes('HrAdmin')} />}
    </Page>
  );
}

/** The button that clocks in and out. */
function Clock() {
  const { t, clock } = useI18n();
  const message = useMessage();
  const duration = useDuration();
  const now = useApi<{ webPunch: WebPunch; wantsPhoto: boolean; photoDays: number; punches: string[]; day: AttendanceDay | null }>('/attendance/today', true, 60);
  const [camera, setCamera] = useState(false);
  const punch = useSend(async (photo: string | undefined) => {
    const at = now.data?.webPunch === 'AtSites' ? await new Promise<GeolocationPosition | null>((done) => {
      if (!navigator.geolocation) return done(null);
      navigator.geolocation.getCurrentPosition(done, () => done(null), { enableHighAccuracy: true, timeout: 15_000 });
    }) : null;
    return api.post<{ at: string }>('/attendance/punches', { latitude: at?.coords.latitude, longitude: at?.coords.longitude, photo });
  }, ({ at }) => { setCamera(false); message(t('punched', { time: clock(at) })); });
  return (
    <Loaded query={now}>{({ webPunch, wantsPhoto, photoDays, punches, day }) => (webPunch === 'Off' && !day) ? null : (
      <Card title={t('todayTitle')}>
        <div className="clock">
          <div><small>{t('arrived')}</small><br /><strong>{day?.in ? clock(day.in) : punches[0] ? clock(punches[0]) : '–'}</strong></div>
          <div><small>{t('left')}</small><br /><strong>{day?.out ? clock(day.out) : '–'}</strong></div>
          {day && <div><Status value={day.status} />{day.shift && <><br /><small>{day.shift} · {clock(day.shiftStart!)} – {clock(day.shiftEnd!)}</small></>}{day.lateMinutes > 0 && <><br /><small>{t('lateBy', { time: duration(day.lateMinutes) })}</small></>}</div>}
          {webPunch !== 'Off' && <button className="primary" disabled={punch.isPending} onClick={() => (wantsPhoto ? setCamera(true) : punch.mutate(undefined))}>{t(punches.length === 0 ? 'clockIn' : 'clockOut')}</button>}
        </div>
        {webPunch === 'AtSites' && <p className="hint">{t('positionNote')}</p>}
        {!camera && <ErrorNote error={punch.error} />}
        {camera && <Camera days={photoDays} busy={punch.isPending} error={punch.error} onPhoto={(photo) => punch.mutate(photo)} onClose={() => setCamera(false)} />}
      </Card>
    )}</Loaded>
  );
}

/** Shows the camera, and gives one small picture as base64. */
function Camera({ days, busy, error, onPhoto, onClose }: { days: number; busy: boolean; error: unknown; onPhoto: (photo: string) => void; onClose: () => void }) {
  const { t, n } = useI18n();
  const video = useRef<HTMLVideoElement>(null);
  const [state, setState] = useState<'waiting' | 'ready' | 'refused'>('waiting');
  useEffect(() => {
    let stream: MediaStream | undefined;
    let closed = false;
    const start = async () => {
      try {
        stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'user', width: { ideal: 640 } } });
        if (closed || !video.current) return stream.getTracks().forEach((track) => track.stop());
        video.current.srcObject = stream;
        await video.current.play();
        setState('ready');
      } catch { if (!closed) setState('refused'); }
    };
    start();
    return () => { closed = true; stream?.getTracks().forEach((track) => track.stop()); };
  }, []);
  const take = () => {
    const source = video.current!;
    const canvas = document.createElement('canvas');
    canvas.width = 480;
    canvas.height = Math.round((480 * source.videoHeight) / source.videoWidth);
    canvas.getContext('2d')!.drawImage(source, 0, 0, canvas.width, canvas.height);
    onPhoto(canvas.toDataURL('image/jpeg', 0.7).split(',')[1]);
  };
  return (
    <FormDialog title={t('photo.title')} submit={t('photo.take')} onClose={onClose} error={error} busy={busy || state !== 'ready'} onSubmit={take}>
      <div className="wide">
        <video ref={video} className="camera" muted playsInline aria-label={t('photo.title')} hidden={state === 'refused'} />
        {state === 'refused' && <p className="notice">{t('photo.refused')}</p>}
        <p className="hint">{t('photo.note', { n: n(days) })}</p>
      </div>
    </FormDialog>
  );
}

function PhotosDialog({ employmentId, date: day, onClose }: { employmentId: string; date: string; onClose: () => void }) {
  const { t, date } = useI18n();
  const list = useApi<{ id: string; at: string }[]>(`/attendance/photos?employmentId=${employmentId}&date=${day}`);
  return (
    <FormDialog title={`${t('photo.list')} · ${date(day)}`} onClose={onClose} error={null} busy={false} onSubmit={onClose}>
      <div className="wide"><Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('photo.none')}</p> : <div className="photos">{all.map((p) => <PunchPicture key={p.id} {...p} />)}</div>}</Loaded></div>
    </FormDialog>
  );
}

function PunchPicture({ id, at }: { id: string; at: string }) {
  const { t, clock } = useI18n();
  const [url, setUrl] = useState<string>();
  useEffect(() => {
    let made: string | undefined;
    let closed = false;
    fileUrl(`/attendance/photos/${id}`).then((u) => { made = u; if (closed) URL.revokeObjectURL(u); else setUrl(u); }, () => {});
    return () => { closed = true; if (made) URL.revokeObjectURL(made); };
  }, [id]);
  return <figure>{url && <img src={url} alt={t('photo.of', { time: clock(at) })} />}<figcaption>{clock(at)}</figcaption></figure>;
}

/** One person's month: their own page, or the tab on an employee's page. */
export function EmployeeAttendance({ id, canAsk, start }: { id: string; canAsk: boolean; start?: string }) {
  const { t, clock, weekday, n } = useI18n();
  const duration = useDuration();
  const days = useDays();
  const [month, setMonth] = useState(start && /^\d{4}-\d{2}$/.test(start) ? start : today().slice(0, 7));
  const [correcting, setCorrecting] = useState<AttendanceDay>();
  const setup = useApi<TimeSetup>('/time/setup');
  const [photos, setPhotos] = useState<string>();
  const [claiming, setClaiming] = useState<AttendanceDay>();
  const [taking, setTaking] = useState<AttendanceDay>();
  const data = useApi<AttendanceMonth>(`/attendance/days?employmentId=${id}&month=${month}-01`);
  const table = (rows: AttendanceDay[]) => (
    <div className="scroll">
      <table>
        <thead><tr><th>{t('date')}</th><th>{t('state')}</th><th>{t('shift')}</th><th>{t('arrived')}</th><th>{t('left')}</th><th>{t('worked')}</th><th>{t('notes')}</th><th /></tr></thead>
        <tbody>
          {rows.map((d) => (
            <tr key={d.date}>
              <td className="nowrap">{weekday(d.date)}</td><td><Status value={d.status} /></td>
              <td className="nowrap">{d.shift && <>{d.shift}<br /><small>{clock(d.shiftStart!)} – {clock(d.shiftEnd!)}</small></>}</td>
              <td>{d.in && clock(d.in)}</td><td>{d.out && clock(d.out)}</td><td>{d.workedMinutes > 0 && duration(d.workedMinutes)}</td>
              <td><DayNotes day={d} /></td>
              <td className="row-actions">
                {setup.data?.settings.wantsPhoto && d.in && <button className="link" onClick={() => setPhotos(d.date)}>{t('photo.list')}</button>}
                {canAsk && !data.data!.isClosed && d.date <= today() && d.status !== 'Upcoming' && d.status !== 'Working' && <button className="link" onClick={() => setCorrecting(d)}>{t('correct')}</button>}
                {canAsk && !data.data!.isClosed && d.overtimeMinutes > d.countedOvertime && d.countedOvertime === 0 && <button className="link" onClick={() => setClaiming(d)}>{t('askOvertime')}</button>}
                {canAsk && !data.data!.isClosed && setup.data?.settings.roster.givesComp && (d.status === 'WeeklyOff' || d.status === 'Holiday') && d.countedOvertime === 0 && d.workedMinutes >= setup.data.settings.roster.compHalfHours * 60 && <button className="link" onClick={() => setTaking(d)}>{t('freeday.ask')}</button>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
  return (
    <>
      <div className="page-head">
        <input className="year" type="month" aria-label={t('month')} value={month} required onChange={(e) => e.target.value && setMonth(e.target.value)} />
        {data.data?.isClosed && <span className="status">{t('monthClosed')}</span>}
      </div>
      <Loaded query={data}>{({ days: list, totals: s }) => list.length === 0 ? <Card><p className="empty">{t('notJudged')}</p></Card> : (
        <>
          <Card>
            <Facts items={[
              [t('workDays'), n(s.workDays)], [t('Present'), days(s.present)], [t('late'), s.late > 0 && t('timesAndMinutes', { n: s.late, time: duration(s.lateMinutes) })],
              [t('Absent'), s.absent > 0 && days(s.absent)], [t('paidLeave'), s.paidLeave > 0 && days(s.paidLeave)], [t('unpaidLeave'), s.unpaidLeave > 0 && days(s.unpaidLeave)],
              [t('worked'), duration(s.workedMinutes)], [t('overtimeCounted'), s.overtimeMinutes > 0 && `${duration(s.countedOvertime)} / ${duration(s.overtimeMinutes)}`],
            ]} />
          </Card>
          <Card>{table(list.filter((d) => d.date <= today()).reverse())}</Card>
          {list.at(-1)!.date > today() && <Card title={t('comingDays')}>{table(list.filter((d) => d.date > today()))}</Card>}
        </>
      )}</Loaded>
      {correcting && <CorrectionDialog employmentId={id} start={{ date: correcting.date, in: correcting.in ?? correcting.shiftStart, out: correcting.out ?? correcting.shiftEnd, reason: '' }} onClose={() => setCorrecting(undefined)} />}
      {photos && <PhotosDialog employmentId={id} date={photos} onClose={() => setPhotos(undefined)} />}
      {taking && <CompDialog employmentId={id} start={{ date: taking.date, reason: '' }} onClose={() => setTaking(undefined)} />}
      {claiming && <OvertimeDialog employmentId={id} start={{ date: claiming.date, minutes: claiming.overtimeMinutes, reason: '' }} onClose={() => setClaiming(undefined)} />}
    </>
  );
}

function DayNotes({ day: d }: { day: AttendanceDay }) {
  const { t } = useI18n();
  const duration = useDuration();
  const days = useDays();
  return <small>{[
    d.holiday, d.leaveType && (d.leave === 1 ? d.leaveType : `${d.leaveType} (${days(d.leave)})`), d.lateMinutes > 0 && t('lateBy', { time: duration(d.lateMinutes) }),
    d.earlyMinutes > 0 && t('earlyBy', { time: duration(d.earlyMinutes) }), d.overtimeMinutes > 0 && t('overtimeOf', { time: duration(d.overtimeMinutes), counted: duration(d.countedOvertime) }),
    d.isCorrected && t('wasCorrected'),
  ].filter(Boolean).join(' · ')}</small>;
}

const hourOf = (value?: string | null) => (value ? (value.split('T')[1] ?? value).slice(0, 5) : '');

export function CorrectionDialog({ employmentId, start, requestId, onClose }: {
  employmentId: string; start: { date: string; in: string | null; out: string | null; reason: string }; requestId?: string; onClose: () => void;
}) {
  const { t, date } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => {
    const body = { ...Object.fromEntries(form), date: start.date, employmentId };
    return requestId ? api.put(`/attendance/corrections/${requestId}`, body) : api.post('/attendance/corrections', body);
  }, () => { message(t('sent')); onClose(); });
  return (
    <FormDialog title={`${t('correction')} · ${date(start.date)}`} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <Field label={t('arrived')}><input name="in" type="time" required defaultValue={hourOf(start.in)} /></Field>
      <Field label={t('left')}><input name="out" type="time" required defaultValue={hourOf(start.out)} /></Field>
      <div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={500} defaultValue={start.reason} /></Field></div>
      <p className="wide hint">{t('correctionNote')}</p>
    </FormDialog>
  );
}

export function OvertimeDialog({ employmentId, start, requestId, onClose }: {
  employmentId: string; start: { date: string; minutes: number; reason: string }; requestId?: string; onClose: () => void;
}) {
  const { t, date } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => {
    const body = { date: start.date, minutes: Number(form.get('minutes')), reason: form.get('reason'), employmentId };
    return requestId ? api.put(`/attendance/overtime/${requestId}`, body) : api.post('/attendance/overtime', body);
  }, () => { message(t('sent')); onClose(); });
  return (
    <FormDialog title={`${t('overtime')} · ${date(start.date)}`} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <Field label={t('overtimeMinutes')}><input name="minutes" type="number" min={1} max={requestId ? undefined : start.minutes} required defaultValue={start.minutes} /></Field>
      <div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={500} defaultValue={start.reason} /></Field></div>
    </FormDialog>
  );
}

export function CompDialog({ employmentId, start, requestId, onClose }: { employmentId: string; start: { date: string; reason: string }; requestId?: string; onClose: () => void }) {
  const { t, date } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => {
    const body = { date: start.date, reason: form.get('reason'), employmentId };
    return requestId ? api.put(`/attendance/comp/${requestId}`, body) : api.post('/attendance/comp', body);
  }, () => { message(t('sent')); onClose(); });
  return (
    <FormDialog title={`${t('freeday.ask')} · ${date(start.date)}`} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={500} defaultValue={start.reason} /></Field></div>
      <p className="wide hint">{t('freeday.note')}</p>
    </FormDialog>
  );
}

function PersonLink({ row }: { row: { id: string; fullName: string; employeeNo: string } }) {
  return <><Link to={`/employees/${row.id}?tab=attendance`}>{row.fullName}</Link><br /><small>{row.employeeNo}</small></>;
}

/** One day of everybody. */
function Board() {
  const { t, n, clock } = useI18n();
  const [date, setDate] = useState(today());
  const [only, setOnly] = useState<DayStatus | 'late' | ''>('');
  const [search, setSearch] = useState('');
  const board = useApi<{ isStarted: boolean; counts: { status: DayStatus; count: number }[]; late: number; items: DayRow[] }>(`/attendance/board?date=${date}`, true, date === today() ? 60 : undefined);
  return (
    <>
      <div className="filters">
        <Field label={t('date')}><input type="date" required value={date} onChange={(e) => e.target.value && setDate(e.target.value)} /></Field>
        <Field label={t('search')}><input type="search" value={search} placeholder={t('nameOrId')} onChange={(e) => setSearch(e.target.value)} /></Field>
      </div>
      <Loaded query={board}>{(b) => !b.isStarted ? <Card><p className="empty">{t('notJudged')}</p></Card> : (
        <>
          <div className="actions" style={{ marginBlockEnd: 16 }}>
            {[...b.counts.map((c) => [c.status, t(c.status), c.count] as const), ['late', t('late'), b.late] as const].map(([key, text, count]) => (
              <button key={key} className={only === key ? 'primary' : undefined} aria-pressed={only === key} onClick={() => setOnly(only === key ? '' : key)}>{text}: {n(count)}</button>
            ))}
          </div>
          <Card>
            <div className="scroll">
              <table>
                <thead><tr><th>{t('name')}</th><th>{t('department')}</th><th>{t('state')}</th><th>{t('arrived')}</th><th>{t('left')}</th><th>{t('notes')}</th></tr></thead>
                <tbody>
                  {b.items.filter((r) => (!only || (only === 'late' ? r.day.lateMinutes > 0 : r.day.status === only)) && `${r.fullName} ${r.employeeNo}`.toLowerCase().includes(search.toLowerCase())).slice(0, 300).map((r) => (
                    <tr key={r.id}>
                      <td><PersonLink row={r} /></td><td>{r.department}</td><td><Status value={r.day.status} /></td><td>{r.day.in && clock(r.day.in)}</td><td>{r.day.out && clock(r.day.out)}</td>
                      <td><DayNotes day={r.day} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {b.items.length > 300 && <p className="hint">{t('searchForMore')}</p>}
          </Card>
        </>
      )}</Loaded>
    </>
  );
}

/** What needs somebody's attention. */
function Exceptions() {
  const { t, date, clock } = useI18n();
  const [from, setFrom] = useState(addDays(today(), -6));
  const [to, setTo] = useState(today());
  const list = useApi<{ total: number; items: DayRow[]; often: { id: string; fullName: string; late: number; absent: number }[] }>(`/attendance/exceptions?from=${from}&to=${to}`);
  return (
    <>
      <div className="filters">
        <Field label={t('from')}><input type="date" required value={from} max={to} onChange={(e) => e.target.value && setFrom(e.target.value)} /></Field>
        <Field label={t('to')}><input type="date" required value={to} min={from} onChange={(e) => e.target.value && setTo(e.target.value)} /></Field>
      </div>
      <Loaded query={list}>{(x) => (
        <>
          {x.often.length > 0 && (
            <Card title={t('oftenLate')}>
              <ul className="requests">{x.often.map((o) => <li key={o.id}><Link to={`/employees/${o.id}?tab=attendance`}>{o.fullName}</Link><span>{t('lateAndAbsent', { late: o.late, absent: o.absent })}</span></li>)}</ul>
            </Card>
          )}
          <Card title={t('exceptionsFound', { n: x.total })}>
            {x.items.length === 0 ? <p className="empty">{t('noExceptions')}</p> : (
              <div className="scroll">
                <table>
                  <thead><tr><th>{t('date')}</th><th>{t('name')}</th><th>{t('department')}</th><th>{t('state')}</th><th>{t('arrived')}</th><th>{t('left')}</th><th>{t('notes')}</th></tr></thead>
                  <tbody>
                    {x.items.map((r) => (
                      <tr key={r.id + r.day.date}>
                        <td>{date(r.day.date)}</td><td><PersonLink row={r} /></td><td>{r.department}</td><td><Status value={r.day.status} /></td>
                        <td>{r.day.in && clock(r.day.in)}</td><td>{r.day.out && clock(r.day.out)}</td><td><DayNotes day={r.day} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>
        </>
      )}</Loaded>
    </>
  );
}

function Summary({ canExport }: { canExport: boolean }) {
  const { t, n } = useI18n();
  const duration = useDuration();
  const [month, setMonth] = useState(today().slice(0, 7));
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const rows = useApi<{ total: number; pageSize: number; items: SummaryRow[] }>(`/attendance/summary?month=${month}-01&page=${page}&search=${encodeURIComponent(useDelayed(search))}`);
  const count = (value: number) => (value === 0 ? '–' : n(value));
  return (
    <>
      <div className="filters">
        <Field label={t('month')}><input type="month" value={month} required onChange={(e) => { if (e.target.value) setMonth(e.target.value); setPage(1); }} /></Field>
        <Field label={t('search')}><input type="search" value={search} placeholder={t('nameOrId')} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        {canExport && <button style={{ justifySelf: 'start' }} onClick={() => download(`/attendance/summary.xlsx?month=${month}-01`, `attendance-${month}.xlsx`)}>{t('excel')}</button>}
      </div>
      <Card>
        <Loaded query={rows}>{(p) => (
          <>
            <div className="scroll">
              <table>
                <thead>
                  <tr>
                    <th>{t('name')}</th><th>{t('department')}</th>
                    {(['workDays', 'Present', 'late', 'Absent', 'paidLeave', 'unpaidLeave', 'MissingPunch', 'worked', 'overtimeCounted'] as const).map((key) => <th key={key} className="num">{t(key)}</th>)}
                  </tr>
                </thead>
                <tbody>
                  {p.items.map(({ totals: s, ...r }) => (
                    <tr key={r.id}>
                      <td><PersonLink row={r} /></td><td>{r.department}</td>
                      {[s.workDays, s.present, s.late, s.absent, s.paidLeave, s.unpaidLeave, s.missingPunch].map((value, i) => <td key={i} className="num">{count(value)}</td>)}
                      <td className="num">{s.workedMinutes ? duration(s.workedMinutes) : '–'}</td><td className="num">{s.countedOvertime ? duration(s.countedOvertime) : '–'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
          </>
        )}</Loaded>
      </Card>
    </>
  );
}

const codes: [RegisterCode, 'Present' | 'late' | 'MissingPunch' | 'halfDay' | 'OnLeave' | 'Absent' | 'Holiday' | 'WeeklyOff'][] = [['P', 'Present'], ['L', 'late'], ['M', 'MissingPunch'], ['½', 'halfDay'], ['V', 'OnLeave'], ['A', 'Absent'], ['H', 'Holiday'], ['W', 'WeeklyOff']];

/** One letter for each person and day, as in the attendance book on paper. */
function Register({ canExport }: { canExport: boolean }) {
  const { t, n, date } = useI18n();
  const [month, setMonth] = useState(today().slice(0, 7));
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const rows = useApi<{ total: number; pageSize: number; items: RegisterRow[] }>(`/attendance/register?month=${month}-01&page=${page}&search=${encodeURIComponent(useDelayed(search))}`);
  const dates = Array.from({ length: new Date(Date.UTC(Number(month.slice(0, 4)), Number(month.slice(5)), 0)).getUTCDate() }, (_, i) => `${month}-${String(i + 1).padStart(2, '0')}`);
  const name = (code: RegisterCode) => t(codes.find(([c]) => c === code)![1]);
  return (
    <>
      <div className="filters">
        <Field label={t('month')}><input type="month" value={month} required onChange={(e) => { if (e.target.value) setMonth(e.target.value); setPage(1); }} /></Field>
        <Field label={t('search')}><input type="search" value={search} placeholder={t('nameOrId')} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        <div className="actions">{canExport && <button onClick={() => download(`/attendance/register.xlsx?month=${month}-01`, `register-${month}.xlsx`)}>{t('excel')}</button>}<button onClick={() => window.print()}>{t('print')}</button></div>
      </div>
      <Card>
        <ul className="register-key">{codes.map(([code, text]) => <li key={code}><b className={`code-${code}`}>{code}</b> {t(text)}</li>)}</ul>
        <Loaded query={rows}>{(p) => (
          <>
            <div className="scroll"><table className="grid register">
              <thead><tr><th>{t('name')}</th>{dates.map((d) => <th key={d} title={date(d)}>{n(Number(d.slice(8)))}</th>)}</tr></thead>
              <tbody>{p.items.map((r) => {
                const of = new Map(r.days.map((d) => [d.date, d.code]));
                return <tr key={r.id}><th scope="row"><PersonLink row={r} /></th>{dates.map((d) => { const code = of.get(d); return <td key={d} className={code ? `code-${code}` : undefined} title={code ? `${date(d)}: ${name(code)}` : undefined}>{code}</td>; })}</tr>;
              })}</tbody>
            </table></div>
            <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
          </>
        )}</Loaded>
      </Card>
    </>
  );
}

type Plan = { shiftId: string | null; isUsual: boolean };

/** Who works which shift, week by week. */
function Roster() {
  const { t, date, weekday } = useI18n();
  const message = useMessage();
  const [first, setFirst] = useState(() => addDays(today(), -new Date(today()).getUTCDay()));
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [edits, setEdits] = useState<Record<string, Plan>>({});
  const path = (from: string) => `/attendance/roster?from=${from}&to=${addDays(from, 6)}&page=${page}&search=${encodeURIComponent(late)}`;
  const late = useDelayed(search);
  const setup = useApi<TimeSetup>('/time/setup');
  const rows = useApi<{ total: number; pageSize: number; items: RosterRow[] }>(path(first));
  const save = useSend(() => api.put('/attendance/roster', { items: Object.entries(edits).map(([key, plan]) => ({ employmentId: key.slice(0, 36), date: key.slice(37), ...plan })) }), () => {
    message(t('saved'));
    setEdits({});
  });
  const copy = useSend(async () => {
    const before = await api.get<{ items: RosterRow[] }>(path(addDays(first, -7)));
    const shown = new Set(rows.data?.items.filter((r) => r.canEdit).map((r) => r.id));
    setEdits(Object.fromEntries(before.items.filter((r) => shown.has(r.id)).flatMap((r) => r.days.map((d) => [`${r.id} ${addDays(d.date, 7)}`, { shiftId: d.isUsual ? null : d.shiftId, isUsual: d.isUsual }]))));
  });
  const go = (to: string) => { setFirst(to); setEdits({}); };
  const count = Object.keys(edits).length;
  return (
    <>
      <div className="filters">
        <Field label={t('weekFrom')}><input type="date" required value={first} onChange={(e) => e.target.value && go(e.target.value)} /></Field>
        <Field label={t('search')}><input type="search" value={search} placeholder={t('nameOrId')} onChange={(e) => { setSearch(e.target.value); setPage(1); setEdits({}); }} /></Field>
        <div className="actions"><button onClick={() => go(addDays(first, -7))}>{t('previous')}</button><button onClick={() => go(addDays(first, 7))}>{t('next')}</button></div>
        <button style={{ justifySelf: 'start' }} disabled={copy.isPending} onClick={() => copy.mutate(undefined)}>{t('copyLastWeek')}</button>
      </div>
      <Card title={`${date(first)} – ${date(addDays(first, 6))}`}>
        <Loaded query={rows}>{(p) => (
          <Loaded query={setup}>{({ shifts }) => (
            <>
              <div className="scroll">
                <table className="grid">
                  <thead><tr><th>{t('name')}</th>{[0, 1, 2, 3, 4, 5, 6].map((x) => <th key={x}>{weekday(addDays(first, x))}</th>)}</tr></thead>
                  <tbody>
                    {p.items.map((r) => (
                      <tr key={r.id}>
                        <th>{r.fullName}<br /><small>{r.employeeNo}</small></th>
                        {r.days.map((d) => {
                          const key = `${r.id} ${d.date}`;
                          const plan = edits[key] ?? d;
                          const usual = d.isUsual ? shifts.find((s) => s.id === d.shiftId)?.name ?? t('dayOff') : t('usual');
                          return (
                            <td key={d.date} className={[d.isAway && 'away', !plan.isUsual && 'planned'].filter(Boolean).join(' ') || undefined} title={d.isAway ? t('OnLeave') : undefined}>
                              <select aria-label={`${r.fullName}, ${weekday(d.date)}`} disabled={!r.canEdit} value={plan.isUsual ? 'usual' : plan.shiftId ?? 'off'}
                                onChange={(e) => setEdits({ ...edits, [key]: e.target.value === 'usual' ? { shiftId: null, isUsual: true } : { shiftId: e.target.value === 'off' ? null : e.target.value, isUsual: false } })}>
                                <option value="usual">{usual}</option>
                                <optgroup label={t('plan')}>
                                  {shifts.filter((s) => s.isActive || s.id === plan.shiftId).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                                  <option value="off">{t('dayOff')}</option>
                                </optgroup>
                              </select>
                            </td>
                          );
                        })}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="legend"><span><i style={{ background: '#eaf4ff', borderColor: '#0070f2' }} />{t('planned')}</span><span><i className="away" />{t('OnLeave')}</span><span>{t('rosterNote')}</span></p>
              {count === 0 && <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />}
            </>
          )}</Loaded>
        )}</Loaded>
      </Card>
      <ErrorNote error={copy.error} />
      {count === 0 && <RosterCheck from={first} />}
      {count > 0 && (
        <div className="decision">
          <ErrorNote error={save.error} />
          <div className="actions end">
            <span>{t('changedDays', { n: count })}</span>
            <button onClick={() => { setEdits({}); save.reset(); }}>{t('cancel')}</button>
            <button className="primary" disabled={save.isPending} onClick={() => save.mutate(undefined)}>{t('save')}</button>
          </div>
        </div>
      )}
    </>
  );
}

type MonthState = { month: string; lastDay: string; hasEnded: boolean; closedByName: string | null; closedAt: string | null; missingPunches: number; openLeave: number; openOvertime: number };

/** Closing a month, and loading what the clocks wrote. */
function MonthEnd({ canEdit }: { canEdit: boolean }) {
  const { t, n, time } = useI18n();
  const message = useMessage();
  const [month, setMonth] = useState(() => addDays(today().slice(0, 8) + '01', -1).slice(0, 7));
  const [asking, setAsking] = useState(false);
  const state = useApi<MonthState>(`/attendance/months/${month}-01`);
  const change = useSend((what: 'close' | 'open') => api.post(`/attendance/months/${month}-01/${what}`, {}), () => { message(t('saved')); setAsking(false); });
  const load = useSend(async (file: File) => api.post<{ added: number; repeated: number; problemCount: number; problems: { line: number; text: string; code: string }[] }>('/attendance/imports', { text: await file.text() }));
  return (
    <>
      <Card title={t('closeMonth')} actions={<input className="year" type="month" aria-label={t('month')} required value={month} onChange={(e) => e.target.value && setMonth(e.target.value)} />}>
        <Loaded query={state}>{(s) => (
          <>
            {s.closedAt ? <p className="notice">{t('monthClosedBy', { name: s.closedByName!, time: time(s.closedAt) })}</p> : (
              <Facts items={[[t('MissingPunch'), n(s.missingPunches)], [t('openLeave'), n(s.openLeave)], [t('openOvertime'), n(s.openOvertime)]]} />
            )}
            <p className="hint">{t('closeMonthNote')}</p>
            {canEdit && <div className="actions end">{s.closedAt ? <button onClick={() => setAsking(true)}>{t('openMonth')}</button> : <button className="primary" disabled={!s.hasEnded} onClick={() => setAsking(true)}>{t('closeMonth')}</button>}</div>}
            {asking && (
              <FormDialog title={t(s.closedAt ? 'openMonth' : 'closeMonth')} submit={t(s.closedAt ? 'openMonth' : 'closeMonth')} onClose={() => setAsking(false)} error={change.error} busy={change.isPending}
                onSubmit={() => change.mutate(s.closedAt ? 'open' : 'close')}>
                <p className="wide">{t(s.closedAt ? 'openMonthNote' : s.missingPunches + s.openLeave + s.openOvertime > 0 ? 'closeAnyway' : 'closeMonthNote')}</p>
              </FormDialog>
            )}
          </>
        )}</Loaded>
      </Card>
      {canEdit && (
        <Card title={t('importPunches')}>
          <p className="hint">{t('importPunchesNote')}</p>
          <pre>10023,2026-12-20 08:57{'\n'}10023,2026-12-20 18:04</pre>
          <Field label={t('punchFile')}><input type="file" accept=".csv,.txt" disabled={load.isPending} onChange={(e) => { const file = e.target.files?.[0]; if (file) load.mutate(file); e.target.value = ''; }} /></Field>
          <ErrorNote error={load.error} />
          {load.data && (
            <>
              <p className="notice">{t('punchesLoaded', { added: load.data.added, repeated: load.data.repeated, problems: load.data.problemCount })}</p>
              <ul className="requests">{load.data.problems.map((p) => <li key={p.line}><b>{t('row', { n: p.line })}</b><span>{p.text}</span><span className="status bad">{t(`problem.${p.code as 'format' | 'employee' | 'future' | 'closed'}`)}</span></li>)}</ul>
            </>
          )}
        </Card>
      )}
    </>
  );
}
