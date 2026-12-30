import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, useApi, type CompanyGoal, type Cycle, type Goal, type GoalCategory, type GoalData, type GoalHealth, type GoalPriority, type GoalSheet, type Kpi, type GoalsPayload, type PerformanceSetup, type TeamGoals as TeamGoalList } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, newId, today, useMessage, useSave, useSend } from '../ui';

/** How much of the way is done. The bar ends at the target, the number may go past it. */
export function Progress({ percent }: { percent: number }) {
  const { t, n } = useI18n();
  return <span className="progress"><i role="presentation"><i style={{ inlineSize: `${Math.min(percent, 100)}%` }} /></i>{t('percent', { n: n(percent) })}</span>;
}

export function useAmount() {
  const { n } = useI18n();
  return (value: number, unit: string) => (unit === '%' ? `${n(value)}%` : `${n(value)} ${unit}`);
}

type Draft = Omit<GoalData, 'id' | 'start' | 'target' | 'weight'> & { id: string | null; row: string; start: string; target: string; weight: string };
const draftOf = (g: GoalData): Draft => ({ ...g, row: g.id, start: String(g.start), target: String(g.target), weight: String(g.weight) });
const emptyGoal = (due: string): Draft => ({
  id: null, row: newId(), title: '', measure: null, kpiId: null, parentId: null, unit: '%', lowerIsBetter: false, start: '0', target: '100', weight: '', due, category: null, priority: 'Normal', startOn: null, steps: null,
});
const bodyOf = ({ row: _, ...g }: Draft) => ({ ...g, start: Number(g.start), target: Number(g.target), weight: Number(g.weight) });

const categories = ['Business', 'Quality', 'People', 'Development', 'Other'] as const;
const priorities = ['High', 'Normal', 'Low'] as const;
const healths = { OnTrack: 'good', AtRisk: 'wait', Behind: 'bad' } as const;

export function Health({ value }: { value?: GoalHealth | null }) {
  const { t } = useI18n();
  return value ? <span className={`status ${healths[value]}`}>{t(`goal.health.${value}`)}</span> : null;
}

/** Its kind, how urgent it is and when it begins, in one line. */
function About({ goal: g }: { goal: Pick<GoalData, 'startOn'> & { category: string | null; priority: string | null } }) {
  const { t, date } = useI18n();
  const words = [g.category && t(`goal.category.${g.category as GoalCategory}`), g.priority && g.priority !== 'Normal' && t(`goal.priority.${g.priority as GoalPriority}`), g.startOn && t('goal.from', { date: date(g.startOn) })].filter(Boolean);
  return words.length > 0 ? <><br /><small>{words.join(' · ')}</small></> : null;
}

/** The fields of one goal. */
function GoalFields({ goal: g, set, kpis, above }: { goal: Draft; set: (part: Partial<Draft>) => void; kpis: Kpi[]; above?: GoalSheet['above'] }) {
  const { t } = useI18n();
  const pick = (id: string) => {
    const kpi = kpis.find((k) => k.id === id);
    set(kpi ? { kpiId: id, title: g.title || kpi.name, unit: kpi.rules.unit, lowerIsBetter: kpi.rules.lowerIsBetter } : { kpiId: null });
  };
  return (
    <div className="form four">
      <div className="wide"><Field label={t('goal')}><input required maxLength={200} value={g.title} onChange={(e) => set({ title: e.target.value })} /></Field></div>
      {above && (
        <Field label={t('servesGoal')}>
          <select value={g.parentId ?? ''} onChange={(e) => set({ parentId: e.target.value || null })}>
            <option value="">{t('none')}</option>{above.map((a) => <option key={a.key} value={a.key}>{a.title} ({t(a.isCompany ? 'Company' : 'manager')})</option>)}
          </select>
        </Field>
      )}
      <Field label={t('kpi')}><select value={g.kpiId ?? ''} onChange={(e) => pick(e.target.value)}><option value="">{t('none')}</option>{kpis.map((k) => <option key={k.id} value={k.id}>{k.name}</option>)}</select></Field>
      <Field label={t('countedIn')}><input required maxLength={30} value={g.unit} onChange={(e) => set({ unit: e.target.value })} /></Field>
      <Field label={t('better')}><select value={String(g.lowerIsBetter)} onChange={(e) => set({ lowerIsBetter: e.target.value === 'true' })}><option value="false">{t('higherIsBetter')}</option><option value="true">{t('lowerIsBetter')}</option></select></Field>
      <Field label={t('startsAt')}><input type="number" step="0.01" required value={g.start} onChange={(e) => set({ start: e.target.value })} /></Field>
      <Field label={t('target')}><input type="number" step="0.01" required value={g.target} onChange={(e) => set({ target: e.target.value })} /></Field>
      {above && <Field label={t('weightPercent')}><input type="number" min={0} max={100} required value={g.weight} onChange={(e) => set({ weight: e.target.value })} /></Field>}
      <Field label={t('dueOn')}><input type="date" required value={g.due} onChange={(e) => set({ due: e.target.value })} /></Field>
      <Field label={t('goal.category')}><select value={g.category ?? ''} onChange={(e) => set({ category: (e.target.value || null) as Draft['category'] })}><option value="">{t('none')}</option>{categories.map((c) => <option key={c} value={c}>{t(`goal.category.${c}`)}</option>)}</select></Field>
      <Field label={t('goal.priority')}><select value={g.priority} onChange={(e) => set({ priority: e.target.value as Draft['priority'] })}>{priorities.map((p) => <option key={p} value={p}>{t(`goal.priority.${p}`)}</option>)}</select></Field>
      <Field label={t('goal.startOn')}><input type="date" max={g.due} value={g.startOn ?? ''} onChange={(e) => set({ startOn: e.target.value || null })} /></Field>
      <div className="wide"><Field label={t('howMeasured')}><input maxLength={4000} value={g.measure ?? ''} onChange={(e) => set({ measure: e.target.value || null })} /></Field></div>
      <fieldset className="wide steps-of"><legend>{t('goal.steps')}</legend>
        {(g.steps ?? []).map((s) => (
          <div key={s.id}><input required maxLength={200} aria-label={t('goal.step')} placeholder={t('goal.step')} value={s.text} onChange={(e) => set({ steps: g.steps!.map((x) => (x === s ? { ...s, text: e.target.value } : x)) })} />
            <input type="date" required aria-label={t('dueOn')} value={s.due} onChange={(e) => set({ steps: g.steps!.map((x) => (x === s ? { ...s, due: e.target.value } : x)) })} /><button type="button" className="link" onClick={() => set({ steps: g.steps!.filter((x) => x !== s) })}>{t('remove')}</button></div>
        ))}
        {(g.steps?.length ?? 0) < 20 && <button type="button" className="link" onClick={() => set({ steps: [...(g.steps ?? []), { id: newId(), text: '', due: g.due }] })}>{t('goal.addStep')}</button>}
      </fieldset>
    </div>
  );
}

export function GoalsPage() {
  const { cycleId, employmentId } = useParams();
  const { t } = useI18n();
  const cycles = useApi<Cycle[]>('/performance/cycles');
  const sheet = useApi<GoalSheet>(`/performance/cycles/${cycleId}/goals/${employmentId}`);
  const cycle = cycles.data?.find((c) => c.id === cycleId);
  return (
    <>
      <Link to={`/performance?tab=team&cycle=${cycleId}`}>{t('goBack')}</Link>
      <Loaded query={sheet}>{(s) => (
        <Page title={s.employee.fullName} note={`${s.employee.employeeNo} · ${s.employee.position} · ${s.employee.department} · ${cycle?.name ?? ''}`}>{cycle && <Goals cycle={cycle} sheet={s} />}</Page>
      )}</Loaded>
    </>
  );
}

export function MyGoals({ cycle, employmentId }: { cycle: Cycle; employmentId: string }) {
  const sheet = useApi<GoalSheet>(`/performance/cycles/${cycle.id}/goals/${employmentId}`);
  return <Loaded query={sheet}>{(s) => <Goals cycle={cycle} sheet={s} />}</Loaded>;
}

/** The goals that hold, with their progress, and the ones being written. */
function Goals({ cycle, sheet: s }: { cycle: Cycle; sheet: GoalSheet }) {
  const { t, n, date } = useI18n();
  const amount = useAmount();
  const [reporting, setReporting] = useState<GoalSheet['goals'][number]>();
  const [writing, setWriting] = useState(false);
  const waits = s.planState === 'Submitted';
  // Goals that wait or are half written are shown beside those that hold.
  const proposed = s.planState !== 'Agreed' && s.draft.length > 0;
  if (writing) return <GoalEditor cycle={cycle} sheet={s} onClose={() => setWriting(false)} />;
  return (
    <>
      {waits && s.requestStatus && <p className="notice">{t(s.requestStatus === 'Returned' ? 'goalsReturned' : 'goalsWait')} <Link to={`/approvals/${s.requestId}`}>{t('seeApproval')}</Link></p>}
      <Card title={t('agreedGoals')} actions={s.canPlan && <button className={s.goals.length + s.draft.length === 0 ? 'primary' : undefined} onClick={() => setWriting(true)}>{t(s.goals.length > 0 || s.draft.length > 0 ? 'changeGoals' : 'setGoals')}</button>}>
        {s.goals.length === 0 ? <p className="empty">{t(s.canPlan ? 'noGoalsYet' : 'noGoals')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr><th>{t('goal')}</th><th className="num">{t('weight')}</th><th className="num">{t('target')}</th><th className="num">{t('reached')}</th><th>{t('progress')}</th><th>{t('dueOn')}</th>{s.canReport && <th />}</tr></thead>
              <tbody>
                {s.goals.map((g) => (
                  <tr key={g.id}>
                    <td><b>{g.data.title}</b>{g.data.measure && <><br /><small>{g.data.measure}</small></>}{g.serves && <><br /><small>{t('serves', { name: g.serves })}</small></>}<About goal={g.data} />
                      {g.data.steps && <ul className="steps-done">{g.data.steps.map((x) => { const done = g.doneSteps?.includes(x.id); return <li key={x.id} className={done ? 'done' : undefined}><small>{done ? '✓' : '○'} {x.text} · {date(x.due)}</small>{!done && x.due < today() && <span className="status bad">{t('eng.late')}</span>}</li>; })}</ul>}
                      {g.updates.length > 0 && <details><summary>{t('updatesN', { n: g.updates.length })}</summary><ul>{g.updates.map((u, i) => <li key={i}><small>{date(u.on)} · {amount(u.value, g.data.unit)} · {u.byName}{u.note && `: ${u.note}`}</small></li>)}</ul></details>}</td>
                    <td className="num">{t('percent', { n: n(g.data.weight) })}</td><td className="num nowrap">{amount(g.data.target, g.data.unit)}<br /><small>{t('fromStart', { value: amount(g.data.start, g.data.unit) })}</small></td>
                    <td className="num nowrap">{amount(g.actual, g.data.unit)}</td><td><Progress percent={g.progress} /><Health value={g.health} /></td><td className="nowrap">{date(g.data.due)}</td>
                    {s.canReport && <td className="row-actions"><button className="link" onClick={() => setReporting(g)}>{t('reportProgress')}</button></td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
      {proposed && (
        <Card title={t(waits ? 'proposedGoals' : 'draftGoals')}>
          <ul className="requests">{s.draft.map((g) => <li key={g.id}><b>{g.title}</b><span>{t('target')}: {amount(g.target, g.unit)} · {t('weight')}: {t('percent', { n: n(g.weight) })} · {date(g.due)}</span></li>)}</ul>
        </Card>
      )}
      {reporting && <ProgressDialog goal={reporting} onClose={() => setReporting(undefined)} />}
    </>
  );
}

function ProgressDialog({ goal, onClose }: { goal: Goal; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => api.post(`/performance/goals/${goal.id}/progress`, { value: Number(form.get('value')), note: form.get('note'), health: form.get('health') || null, doneSteps: form.getAll('step') }), onClose);
  return (
    <FormDialog title={goal.data.title} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={`${t('reached')} (${goal.data.unit})`}><input name="value" type="number" step="0.01" required defaultValue={goal.actual} /></Field>
      <Field label={t('goal.health')}><select name="health" defaultValue={goal.health ?? ''}><option value="">{t('none')}</option>{(['OnTrack', 'AtRisk', 'Behind'] as const).map((h) => <option key={h} value={h}>{t(`goal.health.${h}`)}</option>)}</select></Field>
      {goal.data.steps && <fieldset className="wide"><legend>{t('goal.stepsDone')}</legend>{goal.data.steps.map((x) => <Check key={x.id} name="step" value={x.id} on={goal.doneSteps?.includes(x.id)}>{x.text}</Check>)}</fieldset>}
      <div className="wide"><Field label={t('note')}><textarea name="note" maxLength={1000} /></Field></div>
    </FormDialog>
  );
}

function GoalEditor({ cycle, sheet, onClose }: { cycle: Cycle; sheet: GoalSheet; onClose: () => void }) {
  const { t, n } = useI18n();
  const message = useMessage();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const [goals, setGoals] = useState<Draft[]>(() => {
    const from = sheet.planState === 'Agreed' || sheet.draft.length === 0 ? sheet.goals.map((g) => g.data) : sheet.draft;
    return from.length > 0 ? from.map(draftOf) : [emptyGoal(cycle.to)];
  });
  const path = `/performance/cycles/${cycle.id}/goals/${sheet.employee.id}`;
  const save = useSend((submit: boolean) => (submit ? api.post(`${path}/submit`, goals.map(bodyOf)) : api.put(path, goals.map(bodyOf))), (_, submit) => { message(t(submit ? 'sent' : 'saved')); onClose(); });
  const total = goals.reduce((sum, g) => sum + Number(g.weight), 0);
  const most = setup.data?.settings.maxGoals ?? 20;
  const set = (row: string, part: Partial<Draft>) => { save.reset(); setGoals(goals.map((g) => (g.row === row ? { ...g, ...part } : g))); };
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate((e.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'submit'); }}>
      <Card title={t('changeGoals')}>
        <p className="hint">{t('goalsNote', { n: most })}</p>
        {goals.map((g, i) => (
          <div key={g.row} className="line">
            <div className="card-head"><b>{t('goalN', { n: i + 1 })}</b>{goals.length > 1 && <button type="button" className="link" onClick={() => setGoals(goals.filter((x) => x !== g))}>{t('remove')}</button>}</div>
            <GoalFields goal={g} set={(part) => set(g.row, part)} kpis={setup.data?.kpis.filter((k) => k.rules.isActive || k.id === g.kpiId) ?? []} above={sheet.above} />
          </div>
        ))}
        {goals.length < most && <button type="button" onClick={() => setGoals([...goals, emptyGoal(cycle.to)])}>{t('addGoal')}</button>}
        <p className={total === 100 ? 'hint' : 'notice'}>{t('weightsMake', { n: n(total) })}</p>
        <ErrorNote error={save.error} />
        <div className="actions end">
          <button type="button" onClick={onClose}>{t('cancel')}</button><button value="save" disabled={save.isPending}>{t('saveDraft')}</button>
          <button className="primary" value="submit" disabled={save.isPending || total !== 100}>{t('sendToManager')}</button>
        </div>
      </Card>
    </form>
  );
}

export function CompanyGoals({ cycle, isHr }: { cycle: Cycle; isHr: boolean }) {
  const { t, date } = useI18n();
  const amount = useAmount();
  const goals = useApi<CompanyGoal[]>(`/performance/cycles/${cycle.id}/company-goals`);
  const [editing, setEditing] = useState<{ id?: string; data?: GoalData }>();
  const [reporting, setReporting] = useState<Goal>();
  const canEdit = isHr && (cycle.state === 'Goals' || cycle.state === 'Reviews');
  return (
    <Card title={t('companyGoals')} actions={canEdit && <button onClick={() => setEditing({})}>{t('addGoal')}</button>}>
      <p className="hint">{t('companyGoalsNote')}</p>
      <Loaded query={goals}>{(list) => list.length === 0 ? <p className="empty">{t('noCompanyGoals')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('goal')}</th><th className="num">{t('target')}</th><th className="num">{t('reached')}</th><th>{t('progress')}</th><th>{t('dueOn')}</th><th className="num">{t('servedBy')}</th>{canEdit && <th />}</tr></thead>
            <tbody>
              {list.map((g) => (
                <tr key={g.id}>
                  <td><b>{g.data.title}</b>{g.data.measure && <><br /><small>{g.data.measure}</small></>}</td><td className="num nowrap">{amount(g.data.target, g.data.unit)}</td><td className="num nowrap">{amount(g.actual, g.data.unit)}</td>
                  <td><Progress percent={g.progress} /></td><td className="nowrap">{date(g.data.due)}</td><td className="num">{t('goalsN', { n: g.servedBy })}</td>
                  {canEdit && <td className="row-actions"><button className="link" onClick={() => setReporting(g)}>{t('reportProgress')}</button><button className="link" onClick={() => setEditing(g)}>{t('edit')}</button></td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}</Loaded>
      {editing && <CompanyGoalDialog cycle={cycle} id={editing.id} data={editing.data} onClose={() => setEditing(undefined)} />}
      {reporting && <ProgressDialog goal={reporting} onClose={() => setReporting(undefined)} />}
    </Card>
  );
}

function CompanyGoalDialog({ cycle, id, data, onClose }: { cycle: Cycle; id?: string; data?: GoalData; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const [goal, setGoal] = useState(() => (data ? draftOf(data) : emptyGoal(cycle.to)));
  const path = `/performance/cycles/${cycle.id}/company-goals`;
  const done = () => { message(t('saved')); onClose(); };
  const save = useSend(() => (id ? api.put(`${path}/${id}`, bodyOf(goal)) : api.post(path, bodyOf(goal))), done);
  const drop = useSend(() => api.remove(`${path}/${id}`), done);
  return (
    <FormDialog title={t(id ? 'companyGoal' : 'addGoal')} submit={t('save')} onClose={onClose} error={save.error ?? drop.error} busy={save.isPending || drop.isPending} onSubmit={() => save.mutate(undefined)}>
      <div className="wide line"><GoalFields goal={goal} set={(part) => setGoal({ ...goal, ...part })} kpis={setup.data?.kpis.filter((k) => k.rules.isActive || k.id === goal.kpiId) ?? []} /></div>
      {id && <button type="button" className="link" disabled={drop.isPending} onClick={() => drop.mutate(undefined)}>{t('removeGoal')}</button>}
    </FormDialog>
  );
}

/** What stands in a request to agree on goals. */
export function GoalLines({ goals, isChange }: { goals: GoalsPayload['goals']; isChange: boolean }) {
  const { t, n, date } = useI18n();
  const amount = useAmount();
  const old = (value: string, now: string) => value !== now && <><br /><small>{t('was', { value })}</small></>;
  return (
    <div className="scroll">
      <table>
        <thead><tr><th>{t('goal')}</th><th className="num">{t('weight')}</th><th className="num">{t('target')}</th><th>{t('dueOn')}</th></tr></thead>
        <tbody>
          {goals.map((g, i) => (
            <tr key={i}>
              <td><b>{g.title}</b> {g.isNew && isChange && <span className="status info">{t('new')}</span>}{g.measure && <><br /><small>{g.measure}</small></>}{g.serves && <><br /><small>{t('serves', { name: g.serves })}</small></>}<About goal={{ category: g.category ?? null, priority: g.priority ?? null, startOn: g.startOn ?? null }} />{g.steps && <ul>{g.steps.map((x) => <li key={x.id}><small>{x.text} · {date(x.due)}</small></li>)}</ul>}</td>
              <td className="num">{t('percent', { n: n(g.weight) })}{g.oldWeight !== null && old(t('percent', { n: n(g.oldWeight) }), t('percent', { n: n(g.weight) }))}</td>
              <td className="num nowrap">{amount(g.target, g.unit)}{g.oldTarget !== null && old(amount(g.oldTarget, g.unit), amount(g.target, g.unit))}<br /><small>{t('fromStart', { value: amount(g.start, g.unit) })}</small></td><td className="nowrap">{date(g.due)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}


/** How the goals of the team carry those above them, and one goal for several people at once. */
export function TeamGoals({ cycle }: { cycle: Cycle }) {
  const { t, n, date } = useI18n();
  const [giving, setGiving] = useState(false);
  const list = useApi<TeamGoalList>(`/performance/cycles/${cycle.id}/team-goals`);
  return (
    <Card title={t('goal.team')} actions={cycle.state === 'Goals' && list.data && list.data.team.length > 0 && <button className="primary" onClick={() => setGiving(true)}>{t('goal.give')}</button>}>
      <p className="hint">{t('goal.teamNote')}</p>
      <Loaded query={list}>{(l) => (
        <>
          {l.goals.length === 0 ? <p className="empty">{t('goal.noneAbove')}</p> : l.goals.map((g) => (
            <details key={g.key} className="above" open={!g.isCompany}>
              <summary><b>{g.title}</b> <small>{t(g.isCompany ? 'Company' : 'goal.mine')} · {t('servedByN', { n: g.servedBy.length })}</small> <Progress percent={g.progress} /></summary>
              {g.servedBy.length === 0 ? <p className="hint">{t('goal.nobodyServes')}</p> : <ul className="requests">{g.servedBy.map((x) => <li key={x.id}><Link to={`/performance/goals/${cycle.id}/${x.employmentId}`}>{x.name}</Link><span>{x.title} · {date(x.due)}</span><Health value={x.health} /><Progress percent={x.progress} /></li>)}</ul>}
            </details>
          ))}
          {l.withoutParent > 0 && <p className="hint">{t('goal.withoutParent', { n: n(l.withoutParent) })}</p>}
          {giving && <GiveDialog cycle={cycle} list={l} onClose={() => setGiving(false)} />}
        </>
      )}</Loaded>
    </Card>
  );
}

function GiveDialog({ cycle, list, onClose }: { cycle: Cycle; list: TeamGoalList; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const setup = useApi<PerformanceSetup>('/performance/setup');
  const [goal, setGoal] = useState(() => emptyGoal(cycle.to));
  const [people, setPeople] = useState(() => list.team.map((p) => p.id));
  const [passed, setPassed] = useState<string[]>();
  const send = useSend(() => api.post<{ passedOver: string[] }>(`/performance/cycles/${cycle.id}/team-goals`, { goal: bodyOf(goal), employmentIds: people }), (r) => { if (r.passedOver.length > 0) setPassed(r.passedOver); else { message(t('saved')); onClose(); } });
  if (passed) return <FormDialog title={t('goal.give')} onClose={onClose} onSubmit={() => {}} error={null} busy={false}><p className="wide notice">{t('goal.passedOver', { names: passed.join(', ') })}</p></FormDialog>;
  return (
    <FormDialog title={t('goal.give')} submit={t('goal.give')} onClose={onClose} error={send.error} busy={send.isPending || people.length === 0} onSubmit={() => send.mutate(undefined)}>
      <p className="wide hint">{t('goal.giveNote')}</p>
      <fieldset className="wide"><legend>{t('goal.toWhom')}</legend>{list.team.map((p) => <Check key={p.id} name="who" value={p.id} on={people.includes(p.id)} onChange={(on) => setPeople((now) => (on ? [...now, p.id] : now.filter((x) => x !== p.id)))}>{p.name}</Check>)}</fieldset>
      <div className="wide line"><GoalFields goal={goal} set={(part) => setGoal({ ...goal, ...part })} kpis={setup.data?.kpis.filter((k) => k.rules.isActive) ?? []} above={list.goals.map((g) => ({ key: g.key, title: g.title, isCompany: g.isCompany }))} /></div>
    </FormDialog>
  );
}
