import { Fragment, useState } from 'react';
import { api, type Definition, type StepRule, type TriedStep } from '../api';
import { useI18n } from '../i18n';
import { Check, ErrorNote, Field, PersonPicker, useSend, type Choice } from '../ui';
import { FactValue, useStepName } from './Workflow';

const tones = { Decides: 'good', PassedOver: '', NotNeeded: '' } as const;

/** The way of a request from left to right. Steps that decide at the same time stand below each other. */
export function Picture({ definition, steps }: { definition: Definition; steps: StepRule[] }) {
  const { t, label, n } = useI18n();
  const nameOf = useStepName(definition);
  const [person, setPerson] = useState<Choice | null>(null);
  const [byThemselves, setByThemselves] = useState(true);
  const [facts, setFacts] = useState<Record<string, string>>({});
  // An answer belongs to the steps that were asked about.
  const [tried, setTried] = useState<{ of: string; steps: TriedStep[] }>();
  const key = JSON.stringify([steps, person?.id, byThemselves, facts]);
  const send = useSend(() => api.post<TriedStep[]>(`/workflow-definitions/${definition.transactionType}/try`, { steps, employmentId: person!.id, byThemselves, facts }), (answer) => setTried({ of: key, steps: answer }));
  const answer = tried?.of === key ? tried.steps : undefined;
  const groups: { step: StepRule; index: number }[][] = [];
  steps.forEach((step, index) => (step.withPrevious && groups.length > 0 ? groups[groups.length - 1].push({ step, index }) : groups.push([{ step, index }])));
  const last = answer?.find((a) => a.step === null);
  const asked = definition.facts.filter((f) => steps.some((s) => s.condition?.fact === f.name));
  const who = (a: TriedStep) => <><small className="who">{a.name ?? (a.role ? `${t(a.role)}${a.holders.length > 0 ? `: ${a.holders.join(', ')}` : ''}` : '–')}</small>{a.role && a.holders.length === 0 && <small className="status bad">{t('flow.noHolder')}</small>}{a.isHrInstead && <small>{t('flow.hrInstead')}</small>}</>;
  return (
    <div className="flow">
      <ol className="flow-line">
        <li><div className="flow-box end">{t('flow.asked')}</div></li>
        {groups.map((group, i) => (
          <li key={i} className={group.length > 1 ? 'both' : undefined}>
            {group.map(({ step, index }) => {
              const a = answer?.find((x) => x.step === index);
              return (
                <div key={index} className={`flow-box ${a && a.result !== 'Decides' ? 'off' : a ? 'on' : ''}`}>
                  <b>{n(index + 1)}. {nameOf(step)}</b>
                  {step.condition && <small>{t('flow.when', { what: `${label(`fact.${step.condition.fact}`, step.condition.fact)} ${t(step.condition.comparison)} ${step.condition.value}` })}</small>}
                  {step.remindAfterDays && <small>{t('flow.remind', { n: step.remindAfterDays })}</small>}
                  {step.escalateAfterDays && step.escalateTo && <small>{t('flow.escalate', { n: step.escalateAfterDays, who: t(step.escalateTo) })}</small>}
                  {a && <>{a.result === 'Decides' && who(a)}<span className={`status ${tones[a.result]}`}>{t(`flow.${a.result}`)}</span></>}
                </div>
              );
            })}
          </li>
        ))}
        {last && <li><div className="flow-box on"><b>{t('flow.hrLast')}</b>{who(last)}</div></li>}
        <li><div className="flow-box end">{t('flow.done')}</div></li>
      </ol>
      <details>
        <summary>{t('flow.try')}</summary>
        <p className="hint">{t('flow.tryNote')}</p>
        <div className="filters">
          <PersonPicker label={t('flow.about')} value={person} onChange={setPerson} />
          {asked.map((f) => <Fragment key={f.name}><Field label={label(`fact.${f.name}`, f.name)}><FactValue fact={f.name} definition={definition} value={facts[f.name] ?? ''} onChange={(value) => setFacts({ ...facts, [f.name]: value })} /></Field></Fragment>)}
          <Check name="byThemselves" on onChange={setByThemselves}>{t('flow.byThemselves')}</Check>
          <button type="button" className="fit" disabled={!person || send.isPending} onClick={() => send.mutate(undefined)}>{t('flow.show')}</button>
        </div>
        <ErrorNote error={send.error} />
      </details>
    </div>
  );
}
