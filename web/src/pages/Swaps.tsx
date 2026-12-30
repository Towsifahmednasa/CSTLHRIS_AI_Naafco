import { useState } from 'react';
import { api, useApi, type Department, type RosterRules, type RosterWarning, type ShiftSwap, type TimeSetup, type WeekDay } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, Check, ErrorNote, Field, FormDialog, Loaded, today, useSave, useSend } from '../ui';

const tones = { Asked: 'wait', Pending: 'wait', Returned: 'wait', Approved: 'good', Declined: 'bad', Rejected: 'bad', Withdrawn: '' } as const;

export function Warnings({ list }: { list: RosterWarning[] }) {
  const { t, date } = useI18n();
  return (
    <ul className="requests">{list.map((w, i) => (
      <li key={i}><div><b>{w.employee ?? `${w.department} · ${w.shift}`}</b><small>{date(w.date)}</small></div><span className="status bad">{t(`roster.${w.kind}`, { n: w.value, limit: w.limit })}</span></li>
    ))}</ul>
  );
}

/** What is wrong with the week that is planned. */
export function RosterCheck({ from }: { from: string }) {
  const { t } = useI18n();
  const warnings = useApi<RosterWarning[]>(`/attendance/roster/warnings?from=${from}&to=${addDays(from, 6)}`);
  return <Loaded query={warnings}>{(list) => <Card title={list.length > 0 ? t('roster.warnings', { n: list.length }) : t('roster.title')}>{list.length === 0 ? <p className="empty">{t('roster.fine')}</p> : <div className="scroll capped"><Warnings list={list} /></div>}</Card>}</Loaded>;
}

/** Exchanging a shift with a colleague. */
export function Swaps() {
  const { t, date } = useI18n();
  const swaps = useApi<{ isOn: boolean; items: ShiftSwap[] }>('/attendance/swaps');
  const [asking, setAsking] = useState(false);
  const answer = useSend(({ id, isYes }: { id: string; isYes: boolean }) => api.post(`/attendance/swaps/${id}/answer`, { isYes }));
  const takeBack = useSend((id: string) => api.post(`/attendance/swaps/${id}/take-back`, {}));
  return (
    <Loaded query={swaps}>{(s) => (
      <Card title={t('swap.title')} actions={s.isOn && <button className="primary" onClick={() => setAsking(true)}>{t('swap.ask')}</button>}>
        <p className="hint">{t(s.isOn ? 'swap.note' : 'swap.off')}</p>
        <ErrorNote error={answer.error ?? takeBack.error} />
        {s.items.length === 0 ? <p className="empty">{t('swap.none')}</p> : (
          <ul className="requests">{s.items.map((x) => (
            <li key={x.id}><div><b>{date(x.date)}{x.otherDate !== x.date && ` + ${date(x.otherDate)}`}</b><small>{[t(x.isMine ? 'swap.youAsked' : 'swap.asksYou', { name: x.with }), x.note].filter(Boolean).join(' · ')}</small></div>
              <span className={`status ${tones[x.state]}`}>{t(`swap.state.${x.state}`)}</span>
              {!x.isMine && x.state === 'Asked' && <span className="row-actions"><button disabled={answer.isPending} onClick={() => answer.mutate({ id: x.id, isYes: true })}>{t('swap.yes')}</button> <button className="link" disabled={answer.isPending} onClick={() => answer.mutate({ id: x.id, isYes: false })}>{t('swap.no')}</button></span>}
              {x.isMine && (x.state === 'Asked' || x.state === 'Pending' || x.state === 'Returned') && <button className="link" disabled={takeBack.isPending} onClick={() => takeBack.mutate(x.id)}>{t('ben.takeBack')}</button>}</li>
          ))}</ul>
        )}
        {asking && <AskDialog onClose={() => setAsking(false)} />}
      </Card>
    )}</Loaded>
  );
}

type Colleague = { id: string; fullName: string; isMe: boolean; shift: string | null; otherShift: string | null };

function AskDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const [first, setFirst] = useState(addDays(today(), 1));
  const [second, setSecond] = useState('');
  const people = useApi<Colleague[]>(`/attendance/swaps/colleagues?date=${first}${second ? `&otherDate=${second}` : ''}`, !!first);
  const me = people.data?.find((p) => p.isMe);
  const plan = (p: Colleague) => `${p.shift ?? t('dayOff')}${second ? ` / ${p.otherShift ?? t('dayOff')}` : ''}`;
  const save = useSave((form) => api.post('/attendance/swaps', { partnerId: form.get('partner'), date: first, otherDate: second || null, note: form.get('note') || null }), onClose);
  return (
    <FormDialog title={t('swap.ask')} submit={t('swap.send')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('swap.day')}><input type="date" required min={today()} value={first} onChange={(e) => setFirst(e.target.value)} /></Field>
      <Field label={t('swap.otherDay')}><input type="date" min={today()} value={second} onChange={(e) => setSecond(e.target.value)} /></Field>
      {me && <p className="wide">{t('swap.yours')}: <b>{plan(me)}</b></p>}
      <div className="wide"><Field label={t('swap.with')}><select name="partner" required defaultValue=""><option value="">{t('choose')}</option>
        {people.data?.filter((p) => !p.isMe).map((p) => <option key={p.id} value={p.id} disabled={!!me && plan(p) === plan(me)}>{p.fullName} · {plan(p)}</option>)}</select></Field></div>
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} /></Field></div>
      <p className="wide hint">{t('swap.askNote')}</p>
    </FormDialog>
  );
}

const weekDays: WeekDay[] = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

/** The rules by which the roster is watched. */
export function RosterRulesForm({ setup: { settings, shifts }, canEdit }: { setup: TimeSetup; canEdit: boolean }) {
  const { t, weekday } = useI18n();
  const departments = useApi<Department[]>('/organization/departments');
  const r = settings.roster;
  const [needs, setNeeds] = useState(r.needs ?? []);
  const set = (index: number, part: object) => setNeeds(needs.map((x, i) => (i === index ? { ...x, ...part } : x)));
  const save = useSave((form) => {
    const number = (name: keyof RosterRules) => Number(form.get(name));
    return api.put('/time/settings', { ...settings, roster: {
      minRestHours: number('minRestHours'), maxDaysInRow: number('maxDaysInRow'), teamAwayPercent: number('teamAwayPercent'), allowsSwap: form.has('allowsSwap'), givesComp: form.has('givesComp'),
      compHalfHours: number('compHalfHours'), compFullHours: number('compFullHours'), needs: needs.filter((x) => x.departmentId && x.shiftId),
    } });
  }, () => {});
  const name = (day: number) => weekday(addDays('2021-01-03', day)).replace(/[\d০-৯, ]/g, '');
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card title={t('roster.title')}>
        <p className="hint">{t('roster.rulesNote')}</p>
        <div className="form">
          <Field label={t('roster.minRest')}><input name="minRestHours" type="number" min={0} max={24} required disabled={!canEdit} defaultValue={r.minRestHours} /></Field>
          <Field label={t('roster.maxRow')}><input name="maxDaysInRow" type="number" min={0} max={31} required disabled={!canEdit} defaultValue={r.maxDaysInRow} /></Field>
          <Field label={t('roster.teamAway')}><input name="teamAwayPercent" type="number" min={0} max={100} required disabled={!canEdit} defaultValue={r.teamAwayPercent} /></Field>
          <div className="wide"><Check name="allowsSwap" on={r.allowsSwap} disabled={!canEdit}>{t('roster.allowsSwap')}</Check></div>
          <div className="wide"><Check name="givesComp" on={r.givesComp} disabled={!canEdit}>{t('roster.givesComp')}</Check></div>
          <Field label={t('roster.half')}><input name="compHalfHours" type="number" min={1} max={24} required disabled={!canEdit} defaultValue={r.compHalfHours} /></Field>
          <Field label={t('roster.full')}><input name="compFullHours" type="number" min={1} max={24} required disabled={!canEdit} defaultValue={r.compFullHours} /></Field>
          <fieldset className="wide"><legend>{t('roster.needs')}</legend>
            <p className="hint">{t('roster.needsNote')}</p>
            {needs.map((x, i) => (
              <div key={i} className="line"><div className="form">
                <Field label={t('department')}><select required disabled={!canEdit} value={x.departmentId} onChange={(e) => set(i, { departmentId: e.target.value })}><option value="">{t('choose')}</option>{departments.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select></Field>
                <Field label={t('shift')}><select required disabled={!canEdit} value={x.shiftId} onChange={(e) => set(i, { shiftId: e.target.value })}><option value="">{t('choose')}</option>{shifts.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
                <Field label={t('roster.day')}><select disabled={!canEdit} value={x.day ?? ''} onChange={(e) => set(i, { day: e.target.value || null })}><option value="">{t('roster.eachDay')}</option>{weekDays.map((d, k) => <option key={d} value={d}>{name(k)}</option>)}</select></Field>
                <Field label={t('roster.people')}><input type="number" min={1} max={10000} required disabled={!canEdit} value={x.people} onChange={(e) => set(i, { people: Number(e.target.value) })} /></Field></div>
                {canEdit && <button type="button" className="link" onClick={() => setNeeds(needs.filter((_, k) => k !== i))}>{t('remove')}</button>}</div>
            ))}
            {canEdit && <button type="button" className="link" onClick={() => setNeeds([...needs, { departmentId: '', shiftId: '', day: null, people: 2 }])}>{t('roster.addNeed')}</button>}
          </fieldset>
        </div>
        <ErrorNote error={save.error} />
        {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
      </Card>
    </form>
  );
}
