import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Department, type DevelopmentStep, type LearningWay, type Me, type PerformanceSetup, type Position, type Readiness, type ScaleStep, type SkillMatrix, type SkillProfile, type Succession } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Field, FormDialog, Loaded, Page, PersonPicker, Tabs, today, useMessage, useSave, useSend, type Choice } from '../ui';
import { NineBox } from './NineBox';
import { useStep } from './Performance';

type Tab = 'mine' | 'people' | 'boxes' | 'succession';
const ways: LearningWay[] = ['Training', 'OnTheJob', 'Mentor', 'Reading', 'Other'];

export function Skills({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const isHr = me.roles.some((r) => r === 'HrAdmin' || r === 'HrHead');
  const names = [...(me.employmentId ? [['mine', t('mine')]] : []), ...(isHr || me.isManager ? [['people', t(isHr ? 'everybody' : 'myTeam')], ['boxes', t('box.title')]] : []), ...(isHr ? [['succession', t('succession')]] : [])] as [Tab, string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? names[0][0];
  return (
    <Page title={t('skills')} note={t('skillsNote')}>
      {names.length > 1 && <Tabs names={names} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />}
      {tab === 'mine' && <Profile id={me.employmentId!} />}
      {tab === 'people' && <Matrix isHr={isHr} />}
      {tab === 'boxes' && <NineBox isHr={isHr} />}
      {tab === 'succession' && <SuccessionPlans />}
    </Page>
  );
}

/** One person: every skill against what the job needs, the steps to grow, and the jobs that can follow. */
export function Profile({ id }: { id: string }) {
  const { t, n, date } = useI18n();
  const step = useStep();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const profile = useApi<SkillProfile>(`/skills/people/${id}`);
  const [marking, setMarking] = useState(false);
  const [editing, setEditing] = useState<DevelopmentStep | 'new' | string>();
  const message = useMessage();
  const done = useSend(({ step: s, isDone }: { step: string; isDone: boolean }) => api.post(`/skills/steps/${s}/done`, { isDone }), () => message(t('saved')));
  return (
    <Loaded query={setup}>{({ settings: { levels } }) => (
      <Loaded query={profile}>{(p) => {
        const groups = [...new Set(p.skills.map((s) => s.group))];
        const level = (value: number | null) => (value === null ? '–' : <><b>{n(value)}</b> {step(levels, value)}</>);
        return (
          <>
            <Card title={t('skillsAndNeed')} actions={p.skills.length > 0 && <button onClick={() => setMarking(true)}>{t(p.isSelf ? 'markOwnLevels' : 'markLevels')}</button>}>
              {p.skills.length === 0 ? <p className="empty">{t('noSkills')}</p> : (
                <div className="scroll">
                  <table>
                    <thead><tr><th>{t('skill')}</th><th>{t('needed')}</th><th>{t('managerSees')}</th><th>{t('ownView')}</th><th /></tr></thead>
                    {groups.map((group) => (
                      <tbody key={group}>
                        <tr><th colSpan={5} scope="rowgroup">{group}</th></tr>
                        {p.skills.filter((s) => s.group === group).map((s) => {
                          const gap = s.need === null ? 0 : s.need - (s.level ?? 0);
                          return (
                            <tr key={s.id}>
                              <td><b>{s.name}</b>{s.about && <><br /><small>{s.about}</small></>}{s.trainings.length > 0 && <><br /><small>{t('helpfulTrainings')}: {p.isSelf ? <Link to="/training?tab=catalogue">{s.trainings.map((x) => x.title).join(', ')}</Link> : s.trainings.map((x) => x.title).join(', ')}</small></>}</td><td>{level(s.need)}</td>
                              <td>{level(s.level)}{s.seenOn && <><br /><small>{s.seenBy} · {date(s.seenOn)}{s.note && ` · ${s.note}`}</small></>}</td><td>{level(s.own)}</td>
                              <td className="row-actions">{s.need !== null && <span className={`status ${gap > 0 ? 'wait' : 'good'}`}>{s.level === null ? t('notSeenYet') : gap > 0 ? t('levelsMissing', { n: gap }) : t('fits')}</span>}
                                {gap > 0 && <button className="link" onClick={() => setEditing(s.id)}>{t('addStepToGrow')}</button>}</td>
                            </tr>
                          );
                        })}
                      </tbody>
                    ))}
                  </table>
                </div>
              )}
            </Card>
            <Card title={t('developmentPlan')} actions={<button onClick={() => setEditing('new')}>{t('addStepToGrow')}</button>}>
              <ErrorNote error={done.error} />
              {p.steps.length === 0 ? <p className="empty">{t('noSteps')}</p> : (
                <ul className="requests tasks">
                  {p.steps.map((s) => (
                    <li key={s.id}><label><input type="checkbox" checked={!!s.doneOn} disabled={done.isPending} onChange={(e) => done.mutate({ step: s.id, isDone: e.target.checked })} /><span>{s.what}</span></label>
                      <span>{t(`way.${s.way}`)}{s.skill && ` · ${s.skill}`}{s.note && ` · ${s.note}`}</span>
                      <span className={`status ${s.doneOn ? 'good' : s.due < today() ? 'bad' : ''}`}>{s.doneOn ? t('doneOn', { date: date(s.doneOn) }) : date(s.due)}</span><button className="link" onClick={() => setEditing(s)}>{t('edit')}</button></li>
                  ))}
                </ul>
              )}
            </Card>
            {p.next.length > 0 && (
              <Card title={t('nextJobs')}>
                <p className="hint">{t('nextJobsNote')}</p>
                <ul className="requests">{p.next.map((j) => (
                  <li key={j.id}><b>{j.title}</b><span>{j.department} · {j.grade}</span><span className={`status ${j.missing.length === 0 ? 'good' : 'wait'}`}>{j.missing.length === 0 ? t('fits') : t('skillsMissing', { n: j.missing.length })}</span>
                    {j.missing.length > 0 && <div className="given"><small>{j.missing.map((m) => `${m.skill}: ${m.level === null ? '–' : n(m.level)} / ${n(m.need)}`).join(' · ')}</small></div>}</li>
                ))}</ul>
              </Card>
            )}
            {marking && <LevelsDialog profile={p} levels={levels} onClose={() => setMarking(false)} />}
            {editing && <StepDialog profile={p} step={typeof editing === 'object' ? editing : undefined} skillId={typeof editing === 'string' && editing !== 'new' ? editing : undefined} onClose={() => setEditing(undefined)} />}
          </>
        );
      }}</Loaded>
    )}</Loaded>
  );
}

function LevelsDialog({ profile: p, levels, onClose }: { profile: SkillProfile; levels: ScaleStep[]; onClose: () => void }) {
  const { t, n } = useI18n();
  const step = useStep();
  const start = Object.fromEntries(p.skills.map((s) => [s.id, String((p.isSelf ? s.own : s.level) ?? '')]));
  const [values, setValues] = useState<Record<string, string>>(start);
  const changed = p.skills.filter((s) => values[s.id] && values[s.id] !== start[s.id]);
  const save = useSave((form) => api.post(`/skills/people/${p.employee.id}/levels`, changed.map((s) => ({ competencyId: s.id, level: Number(values[s.id]), note: form.get('note') || null }))), onClose);
  return (
    <FormDialog title={p.isSelf ? t('markOwnLevels') : `${t('markLevels')}: ${p.employee.fullName}`} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || changed.length === 0} onSubmit={(form) => save.mutate(form)}>
      <p className="wide hint">{t(p.isSelf ? 'ownLevelsNote' : 'levelsNote')}</p>
      {p.skills.map((s) => (
        <Field key={s.id} label={s.need === null ? s.name : `${s.name} (${t('needsLevel', { n: s.need })})`}>
          <select value={values[s.id]} onChange={(e) => setValues({ ...values, [s.id]: e.target.value })}>{!start[s.id] && <option value="">–</option>}{levels.map((l) => <option key={l.value} value={l.value}>{n(l.value)} · {step(levels, l.value)}</option>)}</select>
        </Field>
      ))}
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={1000} /></Field></div>
    </FormDialog>
  );
}

function StepDialog({ profile, step: s, skillId, onClose }: { profile: SkillProfile; step?: DevelopmentStep; skillId?: string; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => {
    const body = { ...Object.fromEntries(form), competencyId: form.get('competencyId') || null };
    return s ? api.put(`/skills/steps/${s.id}`, body) : api.post(`/skills/people/${profile.employee.id}/steps`, body);
  }, onClose);
  const drop = useSave(() => api.remove(`/skills/steps/${s!.id}`), onClose);
  return (
    <FormDialog title={t(s ? 'developmentPlan' : 'addStepToGrow')} submit={t('save')} onClose={onClose} error={save.error ?? drop.error} busy={save.isPending || drop.isPending} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><Field label={t('whatToDo')}><input name="what" required maxLength={200} defaultValue={s?.what} /></Field></div>
      <Field label={t('skill')}><select name="competencyId" defaultValue={s?.competencyId ?? skillId ?? ''}><option value="">{t('none')}</option>{profile.skills.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
      <Field label={t('wayToLearn')}><select name="way" defaultValue={s?.way ?? 'Training'}>{ways.map((w) => <option key={w} value={w}>{t(`way.${w}`)}</option>)}</select></Field>
      <Field label={t('dueOn')}><input name="due" type="date" required defaultValue={s?.due ?? addDays(today(), 90)} /></Field>
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={1000} defaultValue={s?.note ?? ''} /></Field></div>
      {s && <button type="button" className="link" disabled={drop.isPending} onClick={() => drop.mutate(new FormData())}>{t('remove')}</button>}
    </FormDialog>
  );
}

/** Everybody against every skill. A cell says what is there and what is needed. */
function Matrix({ isHr }: { isHr: boolean }) {
  const { t, n } = useI18n();
  const [department, setDepartment] = useState('');
  const departments = useApi<Department[]>('/organization/departments', isHr);
  const query = department ? `?departmentId=${department}` : '';
  const matrix = useApi<SkillMatrix>(`/skills/matrix${query}`);
  return (
    <Card title={t('skillMatrix')} actions={<button onClick={() => download(`/skills/gaps.xlsx${query}`, 'skill-gaps.xlsx')}>{t('gapsFile')}</button>}>
      {isHr && <div className="filters"><Field label={t('department')}><select value={department} onChange={(e) => setDepartment(e.target.value)}><option value="">{t('all')}</option>{departments.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select></Field></div>}
      <Loaded query={matrix}>{(m) => m.people.length === 0 || m.skills.length === 0 ? <p className="empty">{t(m.skills.length === 0 ? 'noSkills' : 'nobodyFound')}</p> : (
        <>
          <div className="legend"><span><i className="fit-box" />{t('fits')}</span><span><i className="gap-box" />{t('belowNeed')}</span><span>{t('matrixNote')}</span></div>
          {m.isCut && <p className="notice">{t('matrixCut')}</p>}
          <div className="scroll capped">
            <table className="grid matrix">
              <thead><tr><th>{t('employee')}</th>{m.skills.map((s) => <th key={s.id}><span>{s.name}</span></th>)}</tr></thead>
              <tbody>
                <tr><th scope="row">{t('belowNeedN')}</th>{m.skills.map((s) => <td key={s.id}><b>{s.below > 0 ? n(s.below) : '–'}</b></td>)}</tr>
                {m.people.map((p) => (
                  <tr key={p.id}><th scope="row"><Link to={`/employees/${p.id}?tab=skills`}>{p.fullName}</Link><br /><small>{p.position}</small></th>
                    {m.skills.map((s) => {
                      const [need, has] = [p.need[s.id], p.has[s.id]];
                      return <td key={s.id} className={need === undefined ? undefined : (has ?? 0) < need ? 'gap' : 'fits'}>{has === undefined ? '–' : n(has)}{need !== undefined && <small> / {n(need)}</small>}</td>;
                    })}</tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}</Loaded>
    </Card>
  );
}

const riskTones = { Low: 'good', Medium: 'wait', High: 'bad' } as const;
const readiness: Readiness[] = ['Now', 'InAYear', 'Later'];

function SuccessionPlans() {
  const { t } = useI18n();
  const plans = useApi<Succession[]>('/skills/succession');
  const [editing, setEditing] = useState<Succession | 'new'>();
  return (
    <Card title={t('succession')} actions={<button onClick={() => setEditing('new')}>{t('addKeyJob')}</button>}>
      <p className="hint">{t('successionNote')}</p>
      <Loaded query={plans}>{(list) => list.length === 0 ? <p className="empty">{t('noKeyJobs')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('position')}</th><th>{t('heldBy')}</th><th>{t('lossRisk')}</th><th>{t('successors')}</th><th /></tr></thead>
            <tbody>
              {list.map((p) => (
                <tr key={p.positionId}><td><b>{p.position}</b><br /><small>{p.department}</small></td><td>{p.holders.join(', ') || t('vacant')}</td><td><span className={`status ${riskTones[p.risk]}`}>{t(`risk.${p.risk}`)}</span></td>
                  <td>{p.successors.length === 0 ? <span className="status bad">{t('nobodyYet')}</span> : <ul>{p.successors.map((s) => <li key={s.employmentId}>{s.name} · {s.hasLeft ? <span className="status bad">{t('status.Left')}</span> : t(`ready.${s.readiness}`)}{s.note && <small> · {s.note}</small>}</li>)}</ul>}</td>
                  <td className="row-actions"><button className="link" onClick={() => setEditing(p)}>{t('edit')}</button></td></tr>
              ))}
            </tbody>
          </table>
        </div>
      )}</Loaded>
      {editing && <SuccessionDialog plan={editing === 'new' ? undefined : editing} taken={plans.data?.map((p) => p.positionId) ?? []} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

function SuccessionDialog({ plan, taken, onClose }: { plan?: Succession; taken: string[]; onClose: () => void }) {
  const { t } = useI18n();
  const positions = useApi<Position[]>('/organization/positions');
  const [position, setPosition] = useState(plan?.positionId ?? '');
  const [risk, setRisk] = useState<Succession['risk']>(plan?.risk ?? 'Medium');
  const [people, setPeople] = useState<{ person: Choice | null; readiness: Readiness; note: string }[]>(plan?.successors.map((s) => ({ person: { id: s.employmentId, name: s.name }, readiness: s.readiness, note: s.note ?? '' })) ?? []);
  const set = (index: number, part: object) => setPeople(people.map((p, i) => (i === index ? { ...p, ...part } : p)));
  const save = useSave(() => api.put(`/skills/succession/${position}`, { risk, successors: people.filter((p) => p.person).map((p) => ({ employmentId: p.person!.id, readiness: p.readiness, note: p.note || null })) }), onClose);
  const drop = useSave(() => api.remove(`/skills/succession/${position}`), onClose);
  return (
    <FormDialog title={plan?.position ?? t('addKeyJob')} submit={t('save')} onClose={onClose} error={save.error ?? drop.error} busy={save.isPending || drop.isPending} onSubmit={(form) => save.mutate(form)}>
      {!plan && <Field label={t('position')}><select required value={position} onChange={(e) => setPosition(e.target.value)}><option value="">{t('choose')}</option>{positions.data?.filter((p) => p.isActive && !taken.includes(p.id)).map((p) => <option key={p.id} value={p.id}>{p.title} · {p.department}</option>)}</select></Field>}
      <Field label={t('lossRisk')}><select value={risk} onChange={(e) => setRisk(e.target.value as Succession['risk'])}>{(['Low', 'Medium', 'High'] as const).map((r) => <option key={r} value={r}>{t(`risk.${r}`)}</option>)}</select></Field>
      <div className="wide">
        {people.map((p, i) => (
          <div key={i} className="line"><div className="form">
            <PersonPicker label={t('successor')} own value={p.person} onChange={(person) => set(i, { person })} />
            <Field label={t('readiness')}><select value={p.readiness} onChange={(e) => set(i, { readiness: e.target.value })}>{readiness.map((r) => <option key={r} value={r}>{t(`ready.${r}`)}</option>)}</select></Field>
            <Field label={t('note')}><input maxLength={200} value={p.note} onChange={(e) => set(i, { note: e.target.value })} /></Field></div>
            <button type="button" className="link" onClick={() => setPeople(people.filter((_, k) => k !== i))}>{t('remove')}</button></div>
        ))}
        <button type="button" className="link" onClick={() => setPeople([...people, { person: null, readiness: 'InAYear', note: '' }])}>{t('addSuccessor')}</button>
      </div>
      {plan && <button type="button" className="link" disabled={drop.isPending} onClick={() => drop.mutate(new FormData())}>{t('notKeyAnyMore')}</button>}
    </FormDialog>
  );
}
