import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, useApi, type Department, type NineBoxData } from '../api';
import { useI18n } from '../i18n';
import { Card, Field, FormDialog, Loaded, useSave } from '../ui';

type Person = NineBoxData['people'][number];
const steps = [1, 2, 3] as const;

/** How well people work, against what they can still become. */
export function NineBox({ isHr }: { isHr: boolean }) {
  const { t, n, date } = useI18n();
  const [department, setDepartment] = useState('');
  const departments = useApi<Department[]>('/organization/departments', isHr);
  const data = useApi<NineBoxData>(`/skills/nine-box${department ? `?departmentId=${department}` : ''}`);
  const [editing, setEditing] = useState<Person>();
  const save = useSave((form) => api.put(`/skills/people/${editing!.id}/potential`, { level: Number(form.get('level')), note: form.get('note') || null }), () => setEditing(undefined));
  return (
    <Card title={t('box.title')}>
      <p className="hint">{t('box.note')}</p>
      {isHr && <div className="filters"><Field label={t('department')}><select value={department} onChange={(e) => setDepartment(e.target.value)}><option value="">{t('all')}</option>{departments.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select></Field></div>}
      <Loaded query={data}>{(d) => {
        const missing = d.people.filter((p) => p.potential === null || p.performance === null);
        return (
          <>
            <p>{d.cycle ? t('box.from', { cycle: d.cycle }) : t('raise.noRatings')}</p>
            <div className="scroll"><table className="nine">
              <thead><tr><th>{t('box.potential')} ↑ · {t('box.performance')} →</th>{steps.map((x) => <th key={x} scope="col">{t(`box.perf.${x}`)}</th>)}</tr></thead>
              <tbody>{[...steps].reverse().map((y) => (
                <tr key={y}><th scope="row">{t(`box.pot.${y}`)}</th>{steps.map((x) => {
                  const inside = d.people.filter((p) => p.potential === y && p.performance === x);
                  return <td key={x} className={`tone${x + y}`}><small>{t(`box.cell.${y}${x}`)} · <b>{n(inside.length)}</b></small>
                    <div>{inside.slice(0, 30).map((p) => <button key={p.id} className="chip" title={[p.position, p.rating, p.note].filter(Boolean).join(' · ')} onClick={() => setEditing(p)}>{p.fullName}</button>)}{inside.length > 30 && '…'}</div></td>;
                })}</tr>
              ))}</tbody>
            </table></div>
            {missing.length > 0 && <>
              <h3>{t('box.missing', { n: missing.length })}</h3>
              <ul className="requests">{missing.slice(0, 100).map((p) => <li key={p.id}><div><Link to={`/employees/${p.id}?tab=skills`}>{p.fullName}</Link><small>{p.position} · {p.department}</small></div>
                <span>{p.performance === null ? t('box.noRating') : p.rating}</span><span>{p.potential === null ? t('box.noPotential') : t(`box.pot.${p.potential}`)}</span><button className="link" onClick={() => setEditing(p)}>{t('box.set')}</button></li>)}</ul>
            </>}
          </>
        );
      }}</Loaded>
      {editing && (
        <FormDialog title={editing.fullName} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <fieldset className="wide"><legend>{t('box.potential')}</legend>{steps.map((s) => <label key={s} className="check block"><input type="radio" name="level" value={s} required defaultChecked={editing.potential === s} /> <b>{t(`box.pot.${s}`)}</b> · {t(`box.about.${s}`)}</label>)}</fieldset>
          <div className="wide"><Field label={t('box.why')}><textarea name="note" maxLength={2000} rows={3} defaultValue={editing.note ?? ''} /></Field></div>
          <p className="wide hint">{t('box.hidden')}{editing.on && ` ${editing.byName} · ${date(editing.on)}`}</p>
        </FormDialog>
      )}
    </Card>
  );
}
