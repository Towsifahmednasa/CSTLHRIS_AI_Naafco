import { useState } from 'react';
import { api, useApi, type CareerStep, type CompetencyRules, type Department, type Grade, type KpiRules, type PerformanceSettings, type PerformanceSetup, type Position, type ScaleStep, type SkillNeed } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Tabs, useMessage, useSave, useSend } from '../ui';
import { Names, namesOf, store, type Editing } from './PaySetup';
import { useStep } from './Performance';

const tabs = ['scales', 'kpis', 'competencies', 'needs', 'career'] as const;

export function PerformanceSetupPage() {
  const { t } = useI18n();
  const [tab, setTab] = useState<(typeof tabs)[number]>('scales');
  const setup = useApi<PerformanceSetup>('/performance/setup');
  return (
    <Page title={t('performanceSetup')} note={t('performanceSetupNote')}>
      <Tabs names={tabs.map((x) => [x, t(`perfSetup.${x}`)])} current={tab} onChange={setTab} />
      <Loaded query={setup}>{(s) => (
        <>
          {tab === 'scales' && <Scales key={JSON.stringify(s.settings)} settings={s.settings} />}
          {tab === 'kpis' && <Kpis list={s.kpis} />}
          {tab === 'competencies' && <Competencies list={s.competencies} />}
          {tab === 'needs' && <Needs setup={s} />}
          {tab === 'career' && <Career />}
        </>
      )}</Loaded>
    </Page>
  );
}

function Scales({ settings }: { settings: PerformanceSettings }) {
  const { t, n } = useI18n();
  const [s, setS] = useState(settings);
  const save = useSave(() => api.put('/performance/settings', s));
  const set = (key: 'ratings' | 'levels', index: number, part: Partial<ScaleStep>) => setS({ ...s, [key]: s[key].map((x, i) => (i === index ? { ...x, ...part } : x)) });
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData()); }}>
      {(['ratings', 'levels'] as const).map((key) => (
        <Card key={key} title={t(`scale.${key}`)}>
          <p className="hint">{t(`scaleNote.${key}`)}</p>
          {s[key].map((x, i) => (
            <div key={x.value} className="scale"><b>{n(x.value)}</b>
              <input aria-label={`${t('nameEn')} ${x.value}`} required maxLength={100} value={x.name} onChange={(e) => set(key, i, { name: e.target.value })} />
              <input aria-label={`${t('nameBn')} ${x.value}`} lang="bn" maxLength={100} value={x.nameBn ?? ''} onChange={(e) => set(key, i, { nameBn: e.target.value || null })} /></div>
          ))}
        </Card>
      ))}
      <Card title={t('settings')}>
        <div className="form">
          <Field label={t('minAnswers')}><input type="number" min={2} max={10} required value={s.minAnswers} onChange={(e) => setS({ ...s, minAnswers: Number(e.target.value) })} /></Field>
          <Field label={t('maxGoals')}><input type="number" min={1} max={20} required value={s.maxGoals} onChange={(e) => setS({ ...s, maxGoals: Number(e.target.value) })} /></Field>
        </div>
        <p className="hint">{t('minAnswersNote')}</p>
        <ErrorNote error={save.error} />
        <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
      </Card>
    </form>
  );
}

function Kpis({ list }: { list: PerformanceSetup['kpis'] }) {
  const { t } = useI18n();
  const [editing, setEditing] = useState<Editing<KpiRules>>();
  const save = useSave((form) => store('/performance/kpis', editing!.id, form.get('code'), { ...namesOf(form), unit: form.get('unit'), lowerIsBetter: form.get('better') === 'lower', about: form.get('about') }), () => setEditing(undefined));
  const r = editing?.rules ?? {};
  return (
    <Card title={t('perfSetup.kpis')} actions={<button onClick={() => setEditing({ rules: { isActive: true } })}>{t('addKpi')}</button>}>
      <p className="hint">{t('kpisNote')}</p>
      <ul className="requests">{list.map((k) => <li key={k.id}><b>{k.name}</b><span>{k.code} · {k.rules.unit} · {t(k.rules.lowerIsBetter ? 'lowerIsBetter' : 'higherIsBetter')}{k.rules.about && ` · ${k.rules.about}`}</span>{!k.rules.isActive && <span className="status">{t('Closed')}</span>}<button className="link last" onClick={() => setEditing(k)}>{t('edit')}</button></li>)}</ul>
      {editing && (
        <FormDialog title={t(editing.id ? 'kpi' : 'addKpi')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={r} />
          <Field label={t('countedIn')}><input name="unit" required maxLength={30} defaultValue={r.unit ?? '%'} /></Field>
          <Field label={t('better')}><select name="better" defaultValue={r.lowerIsBetter ? 'lower' : 'higher'}><option value="higher">{t('higherIsBetter')}</option><option value="lower">{t('lowerIsBetter')}</option></select></Field>
          <div className="wide"><Field label={t('howMeasured')}><input name="about" maxLength={1000} defaultValue={r.about ?? ''} /></Field></div>
        </FormDialog>
      )}
    </Card>
  );
}

function Competencies({ list }: { list: PerformanceSetup['competencies'] }) {
  const { t } = useI18n();
  const [editing, setEditing] = useState<Editing<CompetencyRules>>();
  const save = useSave((form) => store('/performance/competencies', editing!.id, form.get('code'), { ...namesOf(form), group: form.get('group'), groupBn: form.get('groupBn'), about: form.get('about'), aboutBn: form.get('aboutBn'), inReviews: form.has('inReviews') }), () => setEditing(undefined));
  const r = editing?.rules ?? {};
  return (
    <Card title={t('perfSetup.competencies')} actions={<button onClick={() => setEditing({ rules: { isActive: true } })}>{t('addCompetency')}</button>}>
      <p className="hint">{t('competenciesNote')}</p>
      <ul className="requests">{list.map((c) => <li key={c.id}><b>{c.name}</b><span>{c.code} · {c.group}{c.about && ` · ${c.about}`}</span>{c.rules.inReviews && <span className="status info">{t('inReviews')}</span>}{!c.rules.isActive && <span className="status">{t('Closed')}</span>}<button className="link last" onClick={() => setEditing(c)}>{t('edit')}</button></li>)}</ul>
      {editing && (
        <FormDialog title={t(editing.id ? 'skill' : 'addCompetency')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={r} />
          <Field label={t('groupEn')}><input name="group" required maxLength={200} list="skill-groups" defaultValue={r.group} /></Field>
          <Field label={t('groupBn')}><input name="groupBn" lang="bn" maxLength={200} defaultValue={r.groupBn ?? ''} /></Field>
          <datalist id="skill-groups">{[...new Set(list.map((c) => c.rules.group))].map((g) => <option key={g} value={g} />)}</datalist>
          <div className="wide"><Field label={t('whatItMeans')}><input name="about" maxLength={1000} defaultValue={r.about ?? ''} /></Field></div>
          <div className="wide"><Field label={t('whatItMeansBn')}><input name="aboutBn" lang="bn" maxLength={1000} defaultValue={r.aboutBn ?? ''} /></Field></div>
          <Check name="inReviews" on={r.inReviews}>{t('markedInReviews')}</Check>
        </FormDialog>
      )}
    </Card>
  );
}

/** Which level a job needs, by department and grade. The more exact line wins. */
function Needs({ setup }: { setup: PerformanceSetup }) {
  const needs = useApi<SkillNeed[]>('/skills/needs');
  return <Loaded query={needs}>{(list) => <NeedLines key={JSON.stringify(list)} list={list} setup={setup} />}</Loaded>;
}

function NeedLines({ list, setup }: { list: SkillNeed[]; setup: PerformanceSetup }) {
  const { t, n } = useI18n();
  const step = useStep();
  const message = useMessage();
  const departments = useApi<Department[]>('/organization/departments');
  const grades = useApi<Grade[]>('/organization/grades');
  const [skill, setSkill] = useState('');
  const [lines, setLines] = useState(() => list.map((l, i) => ({ ...l, row: i })));
  const save = useSend(() => api.put('/skills/needs', lines.map(({ row: _, ...l }) => l)), () => message(t('saved')));
  const set = (row: number, part: Partial<SkillNeed>) => { save.reset(); setLines(lines.map((l) => (l.row === row ? { ...l, ...part } : l))); };
  const active = setup.competencies.filter((c) => c.rules.isActive);
  const add = () => setLines([...lines, { competencyId: skill || active[0].id, departmentId: null, gradeId: null, level: 3, row: Math.max(-1, ...lines.map((l) => l.row)) + 1 }]);
  return (
    <Card title={t('perfSetup.needs')} actions={active.length > 0 && <button onClick={add}>{t('addNeed')}</button>}>
      <p className="hint">{t('needsNote')}</p>
      <div className="filters"><Field label={t('skill')}><select value={skill} onChange={(e) => setSkill(e.target.value)}><option value="">{t('all')}</option>{active.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field></div>
      <div className="scroll">
        <table>
          <thead><tr><th>{t('skill')}</th><th>{t('department')}</th><th>{t('grade')}</th><th>{t('needed')}</th><th /></tr></thead>
          <tbody>
            {lines.filter((l) => !skill || l.competencyId === skill).map((l) => (
              <tr key={l.row}>
                <td><select aria-label={t('skill')} value={l.competencyId} onChange={(e) => set(l.row, { competencyId: e.target.value })}>{setup.competencies.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></td>
                <td><select aria-label={t('department')} value={l.departmentId ?? ''} onChange={(e) => set(l.row, { departmentId: e.target.value || null })}><option value="">{t('all')}</option>{departments.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select></td>
                <td><select aria-label={t('grade')} value={l.gradeId ?? ''} onChange={(e) => set(l.row, { gradeId: e.target.value || null })}><option value="">{t('all')}</option>{grades.data?.map((g) => <option key={g.id} value={g.id}>{g.name}</option>)}</select></td>
                <td><select aria-label={t('needed')} value={l.level} onChange={(e) => set(l.row, { level: Number(e.target.value) })}>{setup.settings.levels.map((x) => <option key={x.value} value={x.value}>{n(x.value)} · {step(setup.settings.levels, x.value)}</option>)}</select></td>
                <td className="row-actions"><button className="link" onClick={() => setLines(lines.filter((x) => x !== l))}>{t('remove')}</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {lines.length === 0 && <p className="empty">{t('noNeeds')}</p>}
      <ErrorNote error={save.error} />
      <div className="actions end"><button className="primary" disabled={save.isPending} onClick={() => save.mutate(undefined)}>{t('save')}</button></div>
    </Card>
  );
}

function Career() {
  const { t } = useI18n();
  const steps = useApi<CareerStep[]>('/skills/career');
  const positions = useApi<Position[]>('/organization/positions');
  const [adding, setAdding] = useState(false);
  const save = useSave((form) => api.post('/skills/career', Object.fromEntries(form)), () => setAdding(false));
  const drop = useSend((id: string) => api.remove(`/skills/career/${id}`));
  const options = positions.data?.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.title} · {p.department}</option>);
  return (
    <Card title={t('perfSetup.career')} actions={<button onClick={() => setAdding(true)}>{t('addCareerStep')}</button>}>
      <p className="hint">{t('careerNote')}</p>
      <ErrorNote error={drop.error} />
      <Loaded query={steps}>{(list) => list.length === 0 ? <p className="empty">{t('noCareerSteps')}</p> : (
        <ul className="requests">{list.map((s) => <li key={s.id}><b>{t('careerFromTo', { from: s.from, to: s.to })}</b><button className="link last" disabled={drop.isPending} onClick={() => drop.mutate(s.id)}>{t('remove')}</button></li>)}</ul>
      )}</Loaded>
      {adding && (
        <FormDialog title={t('addCareerStep')} submit={t('save')} onClose={() => setAdding(false)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Field label={t('jobNow')}><select name="fromId" required defaultValue=""><option value="">{t('choose')}</option>{options}</select></Field>
          <Field label={t('jobNext')}><select name="toId" required defaultValue=""><option value="">{t('choose')}</option>{options}</select></Field>
        </FormDialog>
      )}
    </Card>
  );
}
