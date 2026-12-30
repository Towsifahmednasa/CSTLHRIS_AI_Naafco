import { useQuery } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { api, type AudienceRule, type TrainingSetup } from '../api';
import { useI18n } from '../i18n';
import { Field, useDelayed } from '../ui';

export const nobody: AudienceRule = { everyone: false, unitIds: [], positionIds: [], gradeIds: [], locationIds: [], employmentIds: [], hiredFrom: null, hiredTo: null };
export const isSomebody = (a: AudienceRule) => a.everyone || !!a.hiredFrom || !!a.hiredTo || a.unitIds.length + a.positionIds.length + a.gradeIds.length + a.locationIds.length + a.employmentIds.length > 0;

type Person = { id: string; employeeNo: string; fullName: string; position: string; department: string };
type ListKey = 'unitIds' | 'positionIds' | 'gradeIds' | 'locationIds';

/** Who is meant: everybody, or those who fit every list that is filled, and people named one by one. */
export function AudienceForm({ value: a, onChange, setup }: { value: AudienceRule; onChange: (value: AudienceRule) => void; setup: TrainingSetup }) {
  const { t, n } = useI18n();
  const lists: [ListKey, string, { id: string; name: string }[]][] = [['unitIds', t('department'), setup.units], ['positionIds', t('position'), setup.positions], ['gradeIds', t('grade'), setup.grades], ['locationIds', t('lms.place'), setup.locations]];
  const known = useQuery({ queryKey: ['people-to-choose', a.employmentIds], queryFn: () => api.get<Person[]>(`/training/people-to-choose?ids=${a.employmentIds.slice(0, 100).join(',')}`), enabled: a.employmentIds.length > 0, placeholderData: (old) => old });
  const count = useQuery({ queryKey: ['audience', useDelayed(JSON.stringify(a))], queryFn: () => api.post<{ people: number; names: string[] }>('/training/assignments/count', a), enabled: isSomebody(a), placeholderData: (old) => old });
  const drop = (key: ListKey | 'employmentIds', id: string) => onChange({ ...a, [key]: a[key].filter((x) => x !== id) });
  return (
    <div className="wide audience">
      <label className="check"><input type="checkbox" checked={a.everyone} onChange={(e) => onChange({ ...nobody, everyone: e.target.checked, employmentIds: [] })} />{t('lms.everyone')}</label>
      {!a.everyone && (
        <>
          <p className="hint">{t('lms.audienceNote')}</p>
          <div className="form">
            {lists.map(([key, label, all]) => (
              <div key={key}>
                <Field label={label}><select value="" onChange={(e) => onChange({ ...a, [key]: [...a[key], e.target.value] })}><option value="">{t('lms.any')}</option>{all.filter((x) => !a[key].includes(x.id)).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
                <Chips list={a[key].map((id) => ({ id, name: all.find((x) => x.id === id)?.name ?? '–' }))} onRemove={(id) => drop(key, id)} />
              </div>
            ))}
            <Field label={t('lms.hiredFrom')}><input type="date" value={a.hiredFrom ?? ''} onChange={(e) => onChange({ ...a, hiredFrom: e.target.value || null })} /></Field>
            <Field label={t('lms.hiredTo')}><input type="date" value={a.hiredTo ?? ''} onChange={(e) => onChange({ ...a, hiredTo: e.target.value || null })} /></Field>
          </div>
          <PeopleSearch onPick={(id) => !a.employmentIds.includes(id) && onChange({ ...a, employmentIds: [...a.employmentIds, id] })} />
          <Chips list={a.employmentIds.slice(0, 100).map((id) => ({ id, name: known.data?.find((p) => p.id === id)?.fullName ?? '…' }))} onRemove={(id) => drop('employmentIds', id)} />
          {a.employmentIds.length > 100 && <p className="hint">{t('lms.morePeople', { n: a.employmentIds.length - 100 })}</p>}
        </>
      )}
      <p role="status" className="reach">{!isSomebody(a) ? t('lms.chooseWho') : count.data && <><b>{t('lms.reaches', { n: count.data.people })}</b>{count.data.names.length > 0 && <small> {count.data.names.join(', ')}{count.data.people > count.data.names.length && ` + ${n(count.data.people - count.data.names.length)}`}</small>}</>}</p>
    </div>
  );
}

function Chips({ list, onRemove }: { list: { id: string; name: string }[]; onRemove: (id: string) => void }) {
  const { t } = useI18n();
  return list.length === 0 ? null : <ul className="chips">{list.map((x) => <li key={x.id}>{x.name} <button type="button" className="link" aria-label={`${t('remove')}: ${x.name}`} onClick={() => onRemove(x.id)}>×</button></li>)}</ul>;
}

/** A trainer finds everybody here, and learns no more than the name and the job. */
function PeopleSearch({ onPick }: { onPick: (id: string) => void }) {
  const { t } = useI18n();
  const id = useId();
  const [text, setText] = useState('');
  const typed = useDelayed(text);
  const found = useQuery({ queryKey: ['people-to-choose', 'search', typed], queryFn: () => api.get<Person[]>(`/training/people-to-choose?search=${encodeURIComponent(typed)}`), enabled: typed.trim().length > 0 });
  return (
    <div className="field picker">
      <label htmlFor={id}>{t('lms.namedPeople')}</label>
      <input id={id} autoComplete="off" placeholder={t('typeToSearch')} value={text} onChange={(e) => setText(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter') e.preventDefault(); }} />
      {typed.trim() && text && found.data && (
        <ul>{found.data.map((p) => <li key={p.id}><button type="button" className="link" onClick={() => { onPick(p.id); setText(''); }}>{p.fullName}</button><small>{p.employeeNo} · {p.position} · {p.department}</small></li>)}{found.data.length === 0 && <li className="none">{t('nobodyFound')}</li>}</ul>
      )}
    </div>
  );
}

/** Who a rule names, in one line. */
export function useAudienceText() {
  const { t, date } = useI18n();
  return (a: { everyone: boolean; hiredFrom: string | null; hiredTo: string | null }, who: string[], more = 0) =>
    [a.everyone ? t('lms.everyone') : who.join(', '), more > 0 && t('lms.morePeople', { n: more }), a.hiredFrom && `${t('lms.hiredFrom')} ${date(a.hiredFrom)}`, a.hiredTo && `${t('lms.hiredTo')} ${date(a.hiredTo)}`].filter(Boolean).join(' · ');
}
