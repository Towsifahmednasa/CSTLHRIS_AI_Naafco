import { useState } from 'react';
import { api, useApi, type ClockDevice, type LeaveRules, type Shift, type TimeSetup, type WeekDay, type WorkSite } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, PersonPicker, Tabs, today, useSave, useSend, type Choice, startTab } from '../ui';
import { RosterRulesForm } from './Swaps';

const weekDays: WeekDay[] = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const tabs = ['rules', 'shifts', 'roster', 'holidays', 'leaveTypes', 'sites', 'devices'] as const;

export function TimeSetupPage({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const [tab, setTab] = useState(startTab(tabs));
  const setup = useApi<TimeSetup>('/time/setup');
  return (
    <Page title={t('timeSetup')} note={t('timeSetupNote')}>
      <Tabs names={tabs.map((x) => [x, t(x)])} current={tab} onChange={setTab} />
      <Loaded query={setup}>{(s) => (
        <>
          {tab === 'rules' && <Rules key={JSON.stringify(s.settings)} setup={s} canEdit={canEdit} />}
          {tab === 'shifts' && <Shifts setup={s} canEdit={canEdit} />}
          {tab === 'roster' && <RosterRulesForm key={JSON.stringify(s.settings.roster)} setup={s} canEdit={canEdit} />}
          {tab === 'holidays' && <Holidays setup={s} canEdit={canEdit} />}
          {tab === 'leaveTypes' && <LeaveTypes setup={s} canEdit={canEdit} />}
          {tab === 'sites' && <Sites sites={s.sites} canEdit={canEdit} />}
          {tab === 'devices' && <Devices devices={s.devices} canEdit={canEdit} />}
        </>
      )}</Loaded>
    </Page>
  );
}


function Rules({ setup: { settings: s, shifts }, canEdit }: { setup: TimeSetup; canEdit: boolean }) {
  const { t, weekday } = useI18n();
  const save = useSave((form) => api.put('/time/settings', {
    weeklyOff: form.getAll('weeklyOff'), defaultShiftId: form.get('defaultShiftId'), webPunch: form.get('webPunch'), startsOn: form.get('startsOn') || null,
    overtimeNeedsApproval: form.has('overtimeNeedsApproval'), wantsPhoto: form.has('wantsPhoto'), photoDays: Number(form.get('photoDays')),
  }), () => {});
  // 3 January 2021 was a Sunday.
  const name = (day: number) => weekday(addDays('2021-01-03', day)).replace(/[\d০-৯, ]/g, '');
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card>
        {!s.startsOn && <p className="notice">{t('notStarted')}</p>}
        <div className="form">
          <Field label={t('startsOn')}><input name="startsOn" type="date" disabled={!canEdit} defaultValue={s.startsOn ?? ''} /></Field>
          <Field label={t('defaultShift')}><select name="defaultShiftId" disabled={!canEdit} defaultValue={s.defaultShiftId}>{shifts.filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
          <Field label={t('webPunch')}><select name="webPunch" disabled={!canEdit} defaultValue={s.webPunch}>{(['Off', 'Anywhere', 'AtSites'] as const).map((x) => <option key={x} value={x}>{t(`webPunch.${x}`)}</option>)}</select></Field>
          <Field label={t('photoDays')}><input name="photoDays" type="number" min={7} max={365} required disabled={!canEdit} defaultValue={s.photoDays} /></Field>
          <div className="wide"><Check name="wantsPhoto" on={s.wantsPhoto} disabled={!canEdit}>{t('wantsPhoto')}</Check><p className="hint">{t('wantsPhotoNote')}</p></div>
          <Check name="overtimeNeedsApproval" on={s.overtimeNeedsApproval} disabled={!canEdit}>{t('overtimeNeedsApproval')}</Check>
          <fieldset className="wide"><legend>{t('weeklyOff')}</legend>
            <div className="actions">{weekDays.map((d, i) => <Check key={d} name="weeklyOff" value={d} on={s.weeklyOff.includes(d)} disabled={!canEdit}>{name(i)}</Check>)}</div>
          </fieldset>
        </div>
        <ErrorNote error={save.error} />
        {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
      </Card>
    </form>
  );
}

function Shifts({ setup: { shifts }, canEdit }: { setup: TimeSetup; canEdit: boolean }) {
  const { t, clock, n, date } = useI18n();
  const [editing, setEditing] = useState<Partial<Shift>>();
  const [person, setPerson] = useState<Choice | null>(null);
  const assigned = useApi<{ id: string; shiftId: string; from: string }[]>(`/time/shift-assignments?employmentId=${person?.id}`, !!person);
  const save = useSave((form) => {
    const rules = {
      name: form.get('name'), nameBn: form.get('nameBn'), start: form.get('start'), end: form.get('end'), breakMinutes: Number(form.get('breakMinutes')),
      graceMinutes: Number(form.get('graceMinutes')), overtimeAfterMinutes: Number(form.get('overtimeAfterMinutes')), isActive: !form.has('isClosed'),
    };
    return editing!.id ? api.put(`/time/shifts/${editing!.id}`, rules) : api.post('/time/shifts', { code: form.get('code'), rules });
  }, () => setEditing(undefined));
  const assign = useSave((form) => api.post('/time/shift-assignments', { ...Object.fromEntries(form), employmentId: person!.id }), () => {});
  return (
    <>
      <Card title={t('shifts')} actions={canEdit && <button onClick={() => setEditing({})}>{t('addShift')}</button>}>
        <div className="scroll">
          <table>
            <thead><tr><th>{t('name')}</th><th>{t('hours')}</th><th className="num">{t('breakMinutes')}</th><th className="num">{t('graceMinutes')}</th><th className="num">{t('overtimeAfter')}</th><th /></tr></thead>
            <tbody>
              {shifts.map((s) => (
                <tr key={s.id}>
                  <td>{s.name}<br /><small>{s.code}</small></td><td>{clock(s.start)} – {clock(s.end)}{s.end <= s.start && <><br /><small>{t('nextDay')}</small></>}</td>
                  <td className="num">{n(s.breakMinutes)}</td><td className="num">{n(s.graceMinutes)}</td><td className="num">{n(s.overtimeAfterMinutes)}</td>
                  <td className="row-actions">{!s.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => setEditing(s)}>{t('edit')}</button>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      {canEdit && (
        <Card title={t('shiftOfPerson')}>
          <p className="hint">{t('shiftOfPersonNote')}</p>
          <form className="form" onSubmit={(e) => { e.preventDefault(); assign.mutate(new FormData(e.currentTarget)); }}>
            <PersonPicker label={t('employee')} own value={person} onChange={setPerson} />
            <Field label={t('shift')}><select name="shiftId">{shifts.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
            <Field label={t('from')}><input name="from" type="date" required defaultValue={today()} /></Field>
            <div style={{ alignSelf: 'end' }}><button className="primary" disabled={!person || assign.isPending}>{t('save')}</button></div>
          </form>
          <ErrorNote error={assign.error} />
          {person && assigned.data && assigned.data.length > 0 && <ul className="requests">{assigned.data.map((a) => <li key={a.id}><b>{shifts.find((s) => s.id === a.shiftId)?.name}</b><span>{t('fromDate', { date: date(a.from) })}</span></li>)}</ul>}
        </Card>
      )}
      {editing && (
        <FormDialog title={t(editing.id ? 'shift' : 'addShift')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('code')}><input name="code" required maxLength={40} disabled={!!editing.id} defaultValue={editing.code} /></Field>
          <span />
          <Field label={t('nameEn')}><input name="name" required maxLength={200} defaultValue={editing.nameEn} /></Field>
          <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} defaultValue={editing.nameBn ?? ''} /></Field>
          <Field label={t('starts')}><input name="start" type="time" required defaultValue={editing.start?.slice(0, 5)} /></Field>
          <Field label={t('ends')}><input name="end" type="time" required defaultValue={editing.end?.slice(0, 5)} /></Field>
          <Field label={t('breakMinutes')}><input name="breakMinutes" type="number" min={0} max={480} required defaultValue={editing.breakMinutes ?? 60} /></Field>
          <Field label={t('graceMinutes')}><input name="graceMinutes" type="number" min={0} max={240} required defaultValue={editing.graceMinutes ?? 10} /></Field>
          <Field label={t('overtimeAfter')}><input name="overtimeAfterMinutes" type="number" min={0} max={240} required defaultValue={editing.overtimeAfterMinutes ?? 30} /></Field>
          {editing.id && <Check name="isClosed" on={!editing.isActive}>{t('notUsed')}</Check>}
          {editing.id && <p className="wide hint">{t('shiftChangeNote')}</p>}
        </FormDialog>
      )}
    </>
  );
}

function Holidays({ setup: { holidays }, canEdit }: { setup: TimeSetup; canEdit: boolean }) {
  const { t, date } = useI18n();
  const [adding, setAdding] = useState(false);
  const save = useSave((form) => api.post('/time/holidays', Object.fromEntries(form)), () => setAdding(false));
  const remove = useSave((form) => api.remove(`/time/holidays/${form.get('id')}`), () => {});
  const shown = holidays.filter((h) => h.date >= `${Number(today().slice(0, 4)) - 1}-01-01`);
  return (
    <Card title={t('holidays')} actions={canEdit && <button onClick={() => setAdding(true)}>{t('addHoliday')}</button>}>
      <p className="hint">{t('holidaysNote')}</p>
      <ErrorNote error={remove.error} />
      {shown.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
        <ul className="requests">
          {shown.map((h) => (
            <li key={h.id}><b>{h.name}</b><span>{date(h.date)}</span>
              {canEdit && <button className="link" disabled={remove.isPending} onClick={() => { const form = new FormData(); form.set('id', h.id); remove.mutate(form); }}>{t('remove')}</button>}</li>
          ))}
        </ul>
      )}
      {adding && (
        <FormDialog title={t('addHoliday')} submit={t('save')} onClose={() => setAdding(false)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('date')}><input name="date" type="date" required /></Field><span />
          <Field label={t('nameEn')}><input name="name" required maxLength={200} /></Field>
          <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} /></Field>
        </FormDialog>
      )}
    </Card>
  );
}

function LeaveTypes({ setup: { leaveTypes }, canEdit }: { setup: TimeSetup; canEdit: boolean }) {
  const { t, n, language } = useI18n();
  const [editing, setEditing] = useState<{ id?: string; code?: string; rules: Partial<LeaveRules> }>();
  const save = useSave((form) => {
    const number = (key: string) => (form.get(key) ? Number(form.get(key)) : null);
    const rules = {
      name: form.get('name'), nameBn: form.get('nameBn'), daysPerYear: number('daysPerYear'), carryForwardLimit: number('carryForwardLimit') ?? 0, accrual: form.get('accrual'),
      afterMonths: number('afterMonths') ?? 0, maxAtOnce: number('maxAtOnce'), noticeDays: number('noticeDays') ?? 0, documentAfterDays: number('documentAfterDays'),
      encashLimit: number('encashLimit') ?? 0, isPaid: form.has('isPaid'), countsEveryDay: form.has('countsEveryDay'), allowsHalfDay: form.has('allowsHalfDay'),
      onlyThroughHr: form.has('onlyThroughHr'), isActive: !form.has('isClosed'),
    };
    return editing!.id ? api.put(`/leave/types/${editing!.id}`, rules) : api.post('/leave/types', { code: form.get('code'), rules });
  }, () => setEditing(undefined));
  const r = editing?.rules ?? {};
  return (
    <Card title={t('leaveTypes')} actions={canEdit && <button onClick={() => setEditing({ rules: { isPaid: true, accrual: 'Yearly' } })}>{t('addLeaveType')}</button>}>
      <p className="hint">{t('leaveTypesNote')}</p>
      <div className="scroll">
        <table>
          <thead><tr><th>{t('name')}</th><th className="num">{t('daysPerYear')}</th><th className="num">{t('carryForwardLimit')}</th><th className="num">{t('encashLimit')}</th><th>{t('rules')}</th><th /></tr></thead>
          <tbody>
            {leaveTypes.map(({ id, code, rules: x }) => (
              <tr key={id}>
                <td>{(language === 'bn' && x.nameBn) || x.name}<br /><small>{code}</small></td>
                <td className="num">{x.daysPerYear === null ? t('noLimit') : n(x.daysPerYear)}</td><td className="num">{x.carryForwardLimit ? n(x.carryForwardLimit) : '–'}</td>
                <td className="num">{x.encashLimit ? n(x.encashLimit) : '–'}</td>
                <td><small>{[
                  t(x.isPaid ? 'paid' : 'unpaid'), x.accrual === 'Monthly' && t('accrual.Monthly'), x.afterMonths > 0 && t('afterMonthsOf', { n: x.afterMonths }),
                  x.maxAtOnce && t('atMostAtOnce', { n: x.maxAtOnce }), x.noticeDays > 0 && t('noticeOf', { n: x.noticeDays }), x.documentAfterDays !== null && t('documentAfterOf', { n: x.documentAfterDays }),
                  x.onlyThroughHr && t('onlyThroughHr'),
                ].filter(Boolean).join(' · ')}</small></td>
                <td className="row-actions">{!x.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => setEditing({ id, code, rules: x })}>{t('edit')}</button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {editing && (
        <FormDialog title={t(editing.id ? 'leaveType' : 'addLeaveType')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('code')}><input name="code" required maxLength={40} disabled={!!editing.id} defaultValue={editing.code} /></Field>
          <Field label={t('accrual')}><select name="accrual" defaultValue={r.accrual}>{(['Yearly', 'Monthly'] as const).map((x) => <option key={x} value={x}>{t(`accrual.${x}`)}</option>)}</select></Field>
          <Field label={t('nameEn')}><input name="name" required maxLength={200} defaultValue={r.name} /></Field>
          <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} defaultValue={r.nameBn ?? ''} /></Field>
          {([['daysPerYear', 0.5], ['carryForwardLimit', 0.5], ['encashLimit', 0.5], ['afterMonths', 1], ['maxAtOnce', 1], ['noticeDays', 1], ['documentAfterDays', 1]] as const).map(([key, step]) => (
            <Field key={key} label={t(key)}><input name={key} type="number" min={0} max={366} step={step} defaultValue={r[key] ?? ''} /></Field>
          ))}
          <span />
          <Check name="isPaid" on={r.isPaid}>{t('paid')}</Check>
          <Check name="allowsHalfDay" on={r.allowsHalfDay}>{t('allowsHalfDay')}</Check>
          <Check name="countsEveryDay" on={r.countsEveryDay}>{t('countsEveryDay')}</Check>
          <Check name="onlyThroughHr" on={r.onlyThroughHr}>{t('onlyThroughHr')}</Check>
          {editing.id && <Check name="isClosed" on={!r.isActive}>{t('notUsed')}</Check>}
          <p className="wide hint">{t('leaveTypeNote')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

function Sites({ sites, canEdit }: { sites: WorkSite[]; canEdit: boolean }) {
  const { t, n } = useI18n();
  const [editing, setEditing] = useState<Partial<WorkSite>>();
  const [place, setPlace] = useState({ latitude: '', longitude: '' });
  const start = (site: Partial<WorkSite>) => { setEditing(site); setPlace({ latitude: String(site.latitude ?? ''), longitude: String(site.longitude ?? '') }); };
  const save = useSave((form) => {
    const body = { name: form.get('name'), latitude: Number(place.latitude), longitude: Number(place.longitude), radiusMetres: Number(form.get('radiusMetres')), isActive: !form.has('isClosed') };
    return editing!.id ? api.put(`/time/sites/${editing!.id}`, body) : api.post('/time/sites', body);
  }, () => setEditing(undefined));
  return (
    <Card title={t('sites')} actions={canEdit && <button onClick={() => start({})}>{t('addSite')}</button>}>
      <p className="hint">{t('sitesNote')}</p>
      {sites.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
        <ul className="requests">
          {sites.map((s) => <li key={s.id}><b>{s.name}</b><span>{s.latitude}, {s.longitude} · {t('metres', { n: n(s.radiusMetres) })}</span>{!s.isActive && <span className="status">{t('Closed')}</span>}
            {canEdit && <button className="link" onClick={() => start(s)}>{t('edit')}</button>}</li>)}
        </ul>
      )}
      {editing && (
        <FormDialog title={t(editing.id ? 'site' : 'addSite')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={editing.name} /></Field>
          <Field label={t('radius')}><input name="radiusMetres" type="number" min={30} max={5000} required defaultValue={editing.radiusMetres ?? 200} /></Field>
          <Field label={t('latitude')}><input type="number" step="any" min={-90} max={90} required value={place.latitude} onChange={(e) => setPlace({ ...place, latitude: e.target.value })} /></Field>
          <Field label={t('longitude')}><input type="number" step="any" min={-180} max={180} required value={place.longitude} onChange={(e) => setPlace({ ...place, longitude: e.target.value })} /></Field>
          <button type="button" className="link" onClick={() => navigator.geolocation?.getCurrentPosition((p) => setPlace({ latitude: p.coords.latitude.toFixed(6), longitude: p.coords.longitude.toFixed(6) }))}>{t('whereIAm')}</button>
          {editing.id && <Check name="isClosed" on={!editing.isActive}>{t('notUsed')}</Check>}
        </FormDialog>
      )}
    </Card>
  );
}

function Devices({ devices, canEdit }: { devices: ClockDevice[]; canEdit: boolean }) {
  const { t, time } = useI18n();
  const [adding, setAdding] = useState(false);
  const [renewing, setRenewing] = useState<ClockDevice>();
  const [key, setKey] = useState<string>();
  const add = useSave((form) => api.post<{ key: string }>('/time/devices', Object.fromEntries(form)), (r) => { setAdding(false); setKey(r.key); });
  const renew = useSave(() => api.post<{ key: string }>(`/time/devices/${renewing!.id}/key`, {}), (r) => { setRenewing(undefined); setKey(r.key); });
  const toggle = useSend((d: ClockDevice) => api.put(`/time/devices/${d.id}`, { isActive: !d.isActive }));
  return (
    <Card title={t('devices')} actions={canEdit && <button onClick={() => setAdding(true)}>{t('addDevice')}</button>}>
      <p className="hint">{t('devicesNote')}</p>
      {key && <div className="notice"><p>{t('deviceKeyOnce')}</p><code>{key}</code> <button className="link" onClick={() => setKey(undefined)}>{t('closePanel')}</button></div>}
      <ErrorNote error={toggle.error} />
      {devices.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
        <ul className="requests">
          {devices.map((d) => (
            <li key={d.id}><b>{d.name}</b><span>{d.code} · {d.lastSeenAt ? t('lastSeen', { time: time(d.lastSeenAt) }) : t('neverSeen')}</span><span className={`status ${d.isActive ? 'good' : ''}`}>{t(d.isActive ? 'deviceOn' : 'Closed')}</span>
              {canEdit && <><button className="link" onClick={() => setRenewing(d)}>{t('newKey')}</button><button className="link" disabled={toggle.isPending} onClick={() => toggle.mutate(d)}>{t(d.isActive ? 'switchOff' : 'switchOn')}</button></>}</li>
          ))}
        </ul>
      )}
      {adding && (
        <FormDialog title={t('addDevice')} submit={t('save')} onClose={() => setAdding(false)} error={add.error} busy={add.isPending} onSubmit={(form) => add.mutate(form)}>
          <Field label={t('code')}><input name="code" required maxLength={40} /></Field>
          <Field label={t('name')}><input name="name" required maxLength={200} /></Field>
        </FormDialog>
      )}
      {renewing && (
        <FormDialog title={t('newKey')} submit={t('newKey')} onClose={() => setRenewing(undefined)} error={renew.error} busy={renew.isPending} onSubmit={(form) => renew.mutate(form)}>
          <p className="wide">{t('newKeyNote', { name: renewing.name })}</p>
        </FormDialog>
      )}
    </Card>
  );
}
