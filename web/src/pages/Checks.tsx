import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, download, useApi, type DataCheck, type FlawKind, type SetupKey, type SetupStep } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Loaded, Page, useSend } from '../ui';

const parts = [
  ['company', ['company', 'logo', 'areas', 'keyPeople', 'secondStep']], ['people', ['units', 'grades', 'positions', 'personForm', 'employees', 'taskLists']],
  ['time', ['holidays', 'leaveRules', 'clocks']], ['money', ['payRules', 'payBank', 'salaries']], ['start', ['approvalSteps', 'policies', 'letters', 'accounts', 'email']],
] as const satisfies readonly (readonly [string, readonly SetupKey[]])[];

/** What a new company settles before its first day here, in the order in which it makes sense. */
export function SetupPage({ open }: { open: ReadonlySet<string> }) {
  const { t, n, date } = useI18n();
  const steps = useApi<SetupStep[]>('/setup');
  const mark = useSend((s: SetupStep) => api.put(`/setup/${s.key}`, { isDone: !s.mark }));
  return (
    <Page title={t('setup.title')} note={t('setup.note')}>
      <ErrorNote error={mark.error} />
      <Loaded query={steps}>{(all) => {
        const done = all.filter((s) => s.isDone).length;
        return (
          <>
            <Card title={t('setup.progress', { done: n(done), of: n(all.length) })}>
              <progress className="wide" max={all.length} value={done} aria-label={t('setup.title')} />
              {done === all.length && <p>{t('setup.ready')}</p>}
            </Card>
            {parts.map(([part, keys]) => {
              const own = all.filter((s) => (keys as readonly string[]).includes(s.key));
              return own.length > 0 && (
                <Card key={part} title={t(`setup.part.${part}`)}>
                  <ul className="settle">{own.map((s) => {
                    const canOpen = open.has(s.link.split('?')[0]);
                    return (
                      <li key={s.key} className={s.isDone ? 'done' : ''}>
                        <i aria-hidden="true">{s.isDone ? '✓' : ''}</i>
                        <div><b>{canOpen ? <Link to={s.link}>{t(`setup.${s.key}`)}</Link> : t(`setup.${s.key}`)}</b><span>{t(`setup.${s.key}.why`)}</span>
                          {s.mark ? <small>{t('setup.markedBy', { name: s.mark.byName, date: date(s.mark.on) })}</small> : !!s.count && !s.isSeen && <small>{t(s.key === 'salaries' || s.key === 'accounts' ? 'setup.missing' : 'setup.have', { n: n(s.count) })}</small>}</div>
                        {(s.mark || !s.isDone) && <button disabled={mark.isPending} onClick={() => mark.mutate(s)}>{t(s.mark ? 'setup.undo' : s.isSeen ? 'setup.checked' : 'setup.notNeeded')}</button>}
                      </li>
                    );
                  })}</ul>
                </Card>
              );
            })}
          </>
        );
      }}</Loaded>
    </Page>
  );
}

/** Wrong is worse than missing. */
const wrong: FlawKind[] = ['TooYoung', 'ManagerLeft', 'SameNationalId', 'SameAccount', 'LeftWithUser', 'SameEmail', 'SamePhone', 'OutsideBand', 'NoSalary', 'NoAccount', 'NoManager'];

/** What is missing in the records, and what cannot be right. */
export function DataCheckPage() {
  const { t, n, named } = useI18n();
  const check = useApi<DataCheck>('/data-check');
  const [kind, setKind] = useState<FlawKind>();
  const excel = useSend(() => download('/data-check/export.xlsx', 'data-check.xlsx'));
  return (
    <Page title={t('flaw.title')} note={t('flaw.note')} actions={<button disabled={excel.isPending} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>}>
      <ErrorNote error={excel.error} />
      <Loaded query={check}>{(c) => {
        const order = (k: FlawKind) => (wrong.includes(k) ? wrong.indexOf(k) : 100);
        const kinds = [...c.kinds].sort((a, b) => order(a.kind) - order(b.kind) || b.count - a.count);
        const sum = (list: typeof kinds) => list.reduce((total, k) => total + k.count, 0);
        const bad = kinds.filter((k) => wrong.includes(k.kind));
        const shown = kinds.find((k) => k.kind === kind) ?? kinds[0];
        return kinds.length === 0 ? <Card><p className="empty">{t('flaw.none')}</p></Card> : (
          <>
            <div className="kpis">
              <div className={`card ${bad.length ? 'bad-figure' : ''}`}><span>{t('flaw.wrong')}</span><strong>{n(sum(bad))}</strong></div>
              <div className="card"><span>{t('flaw.missing')}</span><strong>{n(sum(kinds) - sum(bad))}</strong></div>
              <div className="card"><span>{t('employees')}</span><strong>{n(c.people)}</strong></div>
            </div>
            <div className="columns side">
              <Card title={t('flaw.kinds')}>
                <ul className="picks">{kinds.map((k) => (
                  <li key={k.kind}><button className="plain" aria-pressed={k === shown} onClick={() => setKind(k.kind)}><span>{t(`flaw.${k.kind}`)}</span><span className={`status ${wrong.includes(k.kind) ? 'bad' : 'wait'}`}>{n(k.count)}</span></button></li>
                ))}</ul>
              </Card>
              <Card title={t(`flaw.${shown.kind}`)}>
                <p className="hint">{t(`flaw.${shown.kind}.why`)}</p>
                <div className="scroll"><table><tbody>{shown.items.map((x, i) => <tr key={i}><td><Link to={x.link}><bdi>{named(x.name)}</bdi></Link></td><td>{x.other && <bdi>{x.other}</bdi>}</td></tr>)}</tbody></table></div>
                {shown.count > shown.items.length && <p className="hint">{t('flaw.more', { n: n(shown.count - shown.items.length) })}</p>}
              </Card>
            </div>
          </>
        );
      }}</Loaded>
    </Page>
  );
}
