import { useState } from 'react';
import { api, useApi, type AssetKind, type Definition, type LeaveKind, type LoanProduct, type Me, type Position, type Reason, type Role, type StepCondition, type StepRule } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Loaded, Page, PersonPicker, useMessage, useSend } from '../ui';
import { typeNames } from './Approvals';
import { Picture } from './WorkflowPicture';

const roles: Role[] = ['HrAdmin', 'HrHead', 'Payroll', 'TrainingManager', 'CaseHandler', 'HelpdeskAgent', 'AssetManager', 'ComplianceOfficer', 'Management'];
const outcomes = ['NoAction', 'VerbalWarning', 'WrittenWarning', 'FinalWarning', 'Suspension', 'Dismissal'] as const;
const yesNo = ['otherDepartment', 'isPaid', 'outsideBand'];
const kinds = ['CurrentManager', 'NewManager', 'DepartmentHead', 'Position', 'Person'] as const;
const emptyStep: StepRule = {
  kind: 'Role', role: 'HrAdmin', targetId: null, withPrevious: false, condition: null, remindAfterDays: null, escalateAfterDays: null, escalateTo: null,
};
/** In recruitment the only manager is the one who will lead the new person. */
const isHiring = (definition: Definition) => definition.transactionType.startsWith('recruitment.');

export function Workflow({ me }: { me: Me }) {
  const { t } = useI18n();
  const definitions = useApi<Definition[]>('/workflow-definitions');
  return (
    <Page title={t('workflow')} note={t('versionNote')}>
      <Loaded query={definitions}>{(all) => all.filter((d) => d.isActive).map((d) =>
        <Editor key={d.id} definition={d} canEdit={me.roles.includes('HrAdmin')} />)}</Loaded>
    </Page>
  );
}

function Editor({ definition, canEdit }: { definition: Definition; canEdit: boolean }) {
  const { t } = useI18n();
  const message = useMessage();
  const [steps, setSteps] = useState(definition.steps);
  const send = useSend(() => api.put(`/workflow-definitions/${definition.transactionType}`, { steps }), () => message(t('saved')));
  const changed = JSON.stringify(steps) !== JSON.stringify(definition.steps);
  const set = (index: number, values: Partial<StepRule>) => setSteps(steps.map((s, i) => (i === index ? { ...s, ...values } : s)));
  const remove = (index: number) => setSteps(steps.filter((_, i) => i !== index).map((s, i) => (i === 0 ? { ...s, withPrevious: false } : s)));
  return (
    <Card title={`${t(typeNames[definition.transactionType])} · ${t('version', { n: definition.version })}`}>
      <Picture definition={definition} steps={steps} />
      <ol className="route">
        {steps.map((step, index) => (
          <li key={index} className={step.withPrevious ? 'with' : undefined}>
            <Step step={step} index={index} definition={definition} canEdit={canEdit} set={(values) => set(index, values)} />
            {canEdit && steps.length > 1 && <button className="link" onClick={() => remove(index)}>{t('remove')}</button>}
          </li>
        ))}
      </ol>
      <ErrorNote error={send.error} />
      {canEdit && (
        <div className="actions end">
          <button disabled={steps.length >= 10} onClick={() => setSteps([...steps, emptyStep])}>{t('addStep')}</button>
          <button className="primary" disabled={!changed || send.isPending} onClick={() => send.mutate(undefined)}>{t('saveVersion')}</button>
        </div>
      )}
    </Card>
  );
}

function Step({ step, index, definition, canEdit, set }: { step: StepRule; index: number; definition: Definition; canEdit: boolean; set: (values: Partial<StepRule>) => void }) {
  const { t, n } = useI18n();
  const positions = useApi<Position[]>('/organization/positions', step.kind === 'Position');
  const [person, setPerson] = useState(step.kind === 'Person' && step.targetId ? { id: step.targetId, name: definition.targetNames[step.targetId] ?? '–' } : null);
  const choose = (value: string) => set(roles.includes(value as Role)
    ? { kind: 'Role', role: value as Role, targetId: null } : { kind: value as StepRule['kind'], role: null, targetId: null });
  const days = (value: number | null, change: (value: number | null) => void) => (
    <input type="number" min={1} max={90} disabled={!canEdit} value={value ?? ''} onChange={(e) => change(e.target.value ? Number(e.target.value) : null)} />
  );
  return (
    <>
      <div className="form">
        <Field label={t('step', { n: n(index + 1) })}>
          <select disabled={!canEdit} value={step.role ?? step.kind} onChange={(e) => choose(e.target.value)}>
            {roles.map((r) => <option key={r} value={r}>{t(r)}</option>)}
            {kinds.filter((k) => k !== 'NewManager' || definition.transactionType.startsWith('employee.')).map((k) => (
              <option key={k} value={k}>{t(k === 'CurrentManager' && isHiring(definition) ? 'hiringManager' : k)}</option>
            ))}
          </select>
        </Field>
        {step.kind === 'Position' && (
          <Field label={t('position')}>
            <select disabled={!canEdit} value={step.targetId ?? ''} onChange={(e) => set({ targetId: e.target.value || null })}>
              <option value="">{t('choose')}</option>
              {positions.data?.filter((p) => p.isActive || p.id === step.targetId).map((p) => <option key={p.id} value={p.id}>{p.title} · {p.department}</option>)}
            </select>
          </Field>
        )}
        {step.kind === 'Person' && <PersonPicker label={t('employee')} value={person} disabled={!canEdit} onChange={(p) => { setPerson(p); set({ targetId: p?.id ?? null }); }} />}
        {index > 0 && (
          <label className="check"><input type="checkbox" disabled={!canEdit} checked={step.withPrevious} onChange={(e) => set({ withPrevious: e.target.checked })} /> {t('withPrevious')}</label>
        )}
      </div>
      <details open={!!(step.condition || step.remindAfterDays || step.escalateAfterDays)}>
        <summary>{t('moreForStep')}</summary>
        <div className="form">
          {definition.facts.length > 0 && <Condition condition={step.condition} definition={definition} canEdit={canEdit} set={(condition) => set({ condition })} />}
          <Field label={t('remindAfter')}>{days(step.remindAfterDays, (remindAfterDays) => set({ remindAfterDays }))}</Field>
          <Field label={t('escalateAfter')}>{days(step.escalateAfterDays, (escalateAfterDays) => set({ escalateAfterDays, escalateTo: escalateAfterDays ? step.escalateTo ?? 'HrHead' : null }))}</Field>
          {step.escalateAfterDays && (
            <Field label={t('escalateTo')}>
              <select disabled={!canEdit} value={step.escalateTo ?? ''} onChange={(e) => set({ escalateTo: e.target.value as Role })}>{roles.map((r) => <option key={r} value={r}>{t(r)}</option>)}</select>
            </Field>
          )}
        </div>
      </details>
    </>
  );
}

/** What a step is called: a role, a manager, or the position or person that it names. */
export function useStepName(definition: Definition) {
  const { t } = useI18n();
  return (step: StepRule) => (step.role ? t(step.role) : t(step.kind === 'CurrentManager' && isHiring(definition) ? 'hiringManager' : step.kind as Exclude<StepRule['kind'], 'Role'>)) + (step.targetId && definition.targetNames[step.targetId] ? `: ${definition.targetNames[step.targetId]}` : '');
}

/** The field for the value of one fact: a number, a word, or a choice from what the company has. */
export function FactValue({ fact, definition, value, onChange, disabled }: { fact: string; definition: Definition; value: string; onChange: (value: string) => void; disabled?: boolean }) {
  const { t, label, language } = useI18n();
  const isNumber = definition.facts.find((f) => f.name === fact)?.isNumber;
  const event = definition.transactionType.split('.')[1];
  const reasons = useApi<Reason[]>('/event-reasons', fact === 'reason');
  const kinds = useApi<LeaveKind[]>('/leave/types', fact === 'leaveType');
  const loans = useApi<LoanProduct[]>('/loans/products', fact === 'loanType');
  const things = useApi<{ id: string; data: AssetKind }[]>('/assets/categories', fact === 'category' && event === 'request');
  const isFree = fact === 'category' && event !== 'request'; // the category of a training is written by hand
  const options = yesNo.includes(fact) ? [['yes', t('yes')], ['no', t('no')]]
    : fact === 'leaveType' ? kinds.data?.map((k) => [k.code, k.name]) ?? []
    : fact === 'loanType' ? loans.data?.map((p) => [p.code, p.name]) ?? []
    : fact === 'outcome' ? outcomes.map((o) => [o, t(`comp.outcome.${o}`)])
    : fact === 'category' ? things.data?.map((c) => [c.data.prefix, (language === 'bn' && c.data.nameBn) || c.data.name]) ?? []
    : reasons.data?.filter((r) => r.event.toLowerCase() === event).map((r) => [r.code, label(`reason.${r.code}`, r.name)]) ?? [];
  return isNumber || isFree ? <input type={isFree ? 'text' : 'number'} maxLength={200} min={0} step="any" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)} /> : (
    <select disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">{t('choose')}</option>{options.map(([code, text]) => <option key={code} value={code}>{text}</option>)}
    </select>
  );
}

function Condition({ condition, definition, canEdit, set }: { condition: StepCondition | null; definition: Definition; canEdit: boolean; set: (value: StepCondition | null) => void }) {
  const { t, label } = useI18n();
  const isNumber = definition.facts.find((f) => f.name === condition?.fact)?.isNumber;
  const start = (name: string) => {
    const fact = definition.facts.find((f) => f.name === name);
    set(fact ? { fact: name, comparison: fact.isNumber ? 'AtLeast' : 'Is', value: yesNo.includes(name) ? 'yes' : '' } : null);
  };
  return (
    <>
      <Field label={t('onlyWhen')}>
        <select disabled={!canEdit} value={condition?.fact ?? ''} onChange={(e) => start(e.target.value)}>
          <option value="">{t('always')}</option>{definition.facts.map((f) => <option key={f.name} value={f.name}>{label(`fact.${f.name}`, f.name)}</option>)}
        </select>
      </Field>
      {condition && (
        <>
          <Field label={t('comparison')}>
            <select disabled={!canEdit} value={condition.comparison} onChange={(e) => set({ ...condition, comparison: e.target.value as StepCondition['comparison'] })}>
              {(isNumber ? (['AtLeast', 'Below'] as const) : (['Is', 'IsNot'] as const)).map((c) => <option key={c} value={c}>{t(c)}</option>)}
            </select>
          </Field>
          <Field label={t('value')}>
            <FactValue fact={condition.fact} definition={definition} disabled={!canEdit} value={condition.value} onChange={(value) => set({ ...condition, value })} />
          </Field>
        </>
      )}
    </>
  );
}
