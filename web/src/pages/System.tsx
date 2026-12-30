import { api, useApi, type SystemQueues, type SystemStatus } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, Loaded, Page, useSend } from '../ui';

export function SystemPage() {
  const { t, n, time, label } = useI18n();
  const status = useApi<SystemStatus>('/system/status', true, 30);
  const queues = useApi<SystemQueues>('/system/queues', true, 30);
  const test = useSend((form: FormData) => api.post<{ sent: boolean; problem: string | null }>('/system/test-email', { to: form.get('to') }));
  const tile = (name: string, good: boolean | null, text: string, note: string) => <div className="card" key={name}><span>{name}</span><p><b className={`status ${good === null ? '' : good ? 'good' : 'bad'}`}>{text}</b></p><small>{note}</small></div>;
  return (
    <Page title={t('sys.title')} note={t('sys.note')}>
      <Loaded query={status}>{(s) => {
        const broken = s.work.filter((w) => w.problem);
        return (
          <>
            <div className="kpis roomy">
              {tile(t('sys.program'), true, t('sys.runs'), t('sys.since', { at: time(s.program.startedAt) }))}
              {tile(t('sys.database'), s.database.missing === 0, t(s.database.missing === 0 ? 'sys.good' : 'sys.updatesMissing'), t('sys.answersIn', { n: n(s.database.milliseconds) }))}
              {tile(t('sys.work'), broken.length === 0, broken.length === 0 ? t('sys.good') : t('sys.problemsN', { n: n(broken.length) }), t('sys.workEvery'))}
              {queues.data && tile(t('sys.email'), queues.data.email.isOn ? queues.data.email.failed === 0 : null, t(!queues.data.email.isOn ? 'sys.notSetUp' : queues.data.email.failed ? 'sys.someFailed' : 'sys.good'), queues.data.email.server ?? t('sys.emailWhere'))}
            </div>
            <div className="columns">
              <Card title={t('sys.program')}><Facts items={[[t('sys.version'), s.program.version], [t('sys.memory'), t('sys.mb', { n: n(s.program.memoryMegabytes) })]]} /></Card>
              <Card title={t('sys.database')}><Facts items={[['SQL Server', `${s.database.edition} ${s.database.version}`], [t('sys.size'), t('sys.mb', { n: n(s.database.megabytes) })], [t('sys.updates'), n(s.database.updates)]]} /></Card>
            </div>
          </>
        );
      }}</Loaded>
      <Loaded query={queues}>{(q) => (
        <Card title={t('sys.queues')}>
          <div className="scroll"><table>
            <thead><tr><th /><th>{t('sys.waiting')}</th><th>{t('sys.sent7')}</th><th>{t('sys.failed7')}</th></tr></thead>
            <tbody>{([['sys.email', q.email], ['int.tab.webhooks', q.webhooks]] as const).map(([name, x]) => <tr key={name}><th>{t(name)}</th><td>{n(x.waiting)}</td><td>{n(x.sent)}</td><td>{n(x.failed)}</td></tr>)}</tbody>
          </table></div>
          {q.email.problems.length > 0 && <ul className="requests">{q.email.problems.map((p, i) => <li key={i}><small>{time(p.at)}</small><span>{p.problem}</span></li>)}</ul>}
          {q.email.isOn ? (
            <form className="filters" onSubmit={(e) => { e.preventDefault(); test.mutate(new FormData(e.currentTarget)); }}>
              <Field label={t('sys.testTo')}><input name="to" type="email" required maxLength={320} /></Field><button disabled={test.isPending}>{t('sys.sendTest')}</button>
            </form>
          ) : <p className="hint">{t('sys.emailNote')}</p>}
          <ErrorNote error={test.error} />
          {test.data && <p className="notice" role="status">{test.data.sent ? t('sys.testSent') : t('sys.testFailed', { problem: test.data.problem ?? '' })}</p>}
          <p className="hint">{t('sys.virusScan')}: {t(q.hasVirusScan ? 'sys.good' : 'sys.notSetUp')}</p>
          <p className="hint">{t('sys.mailbox')}: {t(q.hasMailbox ? 'sys.good' : 'sys.notSetUp')}</p>
          <p className="hint">{t('sys.assistant')}: {t(q.assistant.isOn ? 'sys.good' : 'sys.notSetUp')}</p>
          <p className="hint">{t('sys.vectors')}: {t(!q.assistant.hasVectors ? 'sys.notSetUp' : q.assistant.vectorsAnswer ? 'sys.good' : 'sys.noAnswer')}</p>
        </Card>
      )}</Loaded>
      <Loaded query={status}>{(s) => (
        <Card title={t('sys.work')}>
          {s.work.length === 0 ? <p className="empty">{t('sys.noWork')}</p> : (
            <div className="scroll"><table>
              <thead><tr><th>{t('sys.workName')}</th><th>{t('sys.lastRun')}</th><th>{t('sys.took')}</th><th>{t('state')}</th></tr></thead>
              <tbody>{s.work.map((w) => <tr key={w.work}><td>{label(`work.${w.work}`, w.work)}</td><td>{time(w.lastAt)}</td><td>{t('sys.ms', { n: n(w.milliseconds) })}</td><td><span className={`status ${w.problem ? 'bad' : 'good'}`}>{w.problem ?? t('sys.good')}</span>{w.problem && w.lastGoodAt && <small> {t('sys.lastGood', { at: time(w.lastGoodAt) })}</small>}</td></tr>)}</tbody>
            </table></div>
          )}
        </Card>
      )}</Loaded>
    </Page>
  );
}
