import { useState } from 'react';
import { api, useApi, type Control, type Me } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Loaded, Page, useMessage, useSend } from '../ui';

export function AiControl({ me }: { me: Me }) {
  const { t, n, label, time } = useI18n();
  const control = useApi<Control>('/assistant/control');
  const canEdit = me.roles.includes('HrAdmin');
  const run = useSend(() => api.post('/assistant/checks', {}));
  return (
    <Page title={t('aiControl')} note={t('last30')}>
      <Loaded query={control}>{(c) => (
        <>
          {!c.isSetUp && <p className="notice">{t('assistantOff')}</p>}
          <div className="kpis">
            {([['aiQuestions', n(c.questions)], ['aiPeople', n(c.people)], ['aiFailed', n(c.failed)], ['aiTime', n(Math.round(c.medianMilliseconds / 100) / 10)],
              ['aiRatings', `${n(c.good)} / ${n(c.bad)}`], ['aiTokens', n(c.tokens)]] as const).map(([key, value]) => (
              <div key={key} className="card"><span>{t(key)}</span><strong>{value}</strong></div>
            ))}
          </div>
          <Card title={t('agents')}>
            <p className="hint">{t('extraNote')}</p>
            {c.agents.map((agent) => <Agent key={agent.key} agent={agent} canEdit={canEdit} />)}
          </Card>
          <Card title={t('checks')} actions={canEdit && (
            <button disabled={!c.isSetUp || run.isPending} onClick={() => run.mutate(undefined)}>{t(run.isPending ? 'checksRunning' : 'runChecks')}</button>
          )}>
            <p className="hint">{t('checksNote')}</p>
            <ErrorNote error={run.error} />
            {c.lastCheck && (
              <>
                <p>{t('lastRun', { name: c.lastCheck.byName, at: time(c.lastCheck.at), model: c.lastCheck.model })}</p>
                <ul className="requests">
                  {c.lastCheck.results.map((r) => (
                    <li key={r.case}>
                      <details><summary dir="auto">{r.question}</summary><p className="long" dir="auto">{r.answer}</p></details>
                      <span className={`status ${r.passed ? 'good' : 'bad'}`}>{t(r.passed ? 'passed' : 'notPassed')}</span>
                    </li>
                  ))}
                </ul>
              </>
            )}
          </Card>
          <Card title={t('feedback')}>
            {c.comments.length === 0 ? <p className="empty">{t('noFeedback')}</p> : (
              <ul className="requests">
                {c.comments.map((f, index) => (
                  <li key={index}><b dir="auto">{f.comment}</b><span>{time(f.at)} · {f.agents.map((a) => label(`agent.${a}`, a)).join(', ')}</span></li>
                ))}
              </ul>
            )}
          </Card>
        </>
      )}</Loaded>
    </Page>
  );
}

function Agent({ agent, canEdit }: { agent: Control['agents'][number]; canEdit: boolean }) {
  const { t, n, label } = useI18n();
  const message = useMessage();
  const [isEnabled, setEnabled] = useState(agent.isEnabled);
  const [extraInstructions, setExtra] = useState(agent.extraInstructions ?? '');
  const save = useSend(() => api.put(`/assistant/agents/${agent.key}`, { isEnabled, extraInstructions }), () => message(t('saved')));
  const changed = isEnabled !== agent.isEnabled || extraInstructions.trim() !== (agent.extraInstructions ?? '');
  return (
    <div className="agent">
      <div>
        <h3>{label(`agent.${agent.key}`, agent.key)}</h3>
        <label><input type="checkbox" checked={isEnabled} disabled={!canEdit} onChange={(event) => setEnabled(event.target.checked)} /> {t('agentOn')}</label>
        <p><small>{t('canUse')}: {agent.tools.map((tool) => label(`tool.${tool}`, tool)).join(', ')}</small></p>
        <p><small>{t('aiQuestions')}: {n(agent.questions)}</small></p>
      </div>
      <Field label={t('extraInstructions')}>
        <textarea value={extraInstructions} disabled={!canEdit} maxLength={2000} dir="auto" onChange={(event) => setExtra(event.target.value)} />
      </Field>
      <ErrorNote error={save.error} />
      {canEdit && changed && <div className="actions end"><button className="primary" disabled={save.isPending} onClick={() => save.mutate(undefined)}>{t('save')}</button></div>}
    </div>
  );
}
