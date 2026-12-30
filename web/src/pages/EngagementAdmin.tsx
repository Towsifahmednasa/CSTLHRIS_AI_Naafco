import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { api, useApi, type EngagementOverview, type EngagementSettings, type Listed, type Me, type SurveyRow, type SurveyState } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, Loaded, Page, Tabs, useSave, useSend } from '../ui';

const tones: Record<SurveyState, string> = { Draft: 'wait', Planned: 'info', Open: 'good', Closed: '' };

export function EngagementAdmin({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const isHr = me.roles.includes('HrAdmin') || me.roles.includes('HrHead');
  const tabs = (['overview', 'surveys', ...(isHr ? ['settings'] : [])]) as ('overview' | 'surveys' | 'settings')[];
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'overview';
  const settings = useApi<EngagementSettings>('/engagement/settings', isHr);
  return (
    <Page title={t('engagementAdmin')} note={t('engagementAdminNote')}>
      <Tabs names={tabs.map((x) => [x, t(`eng.admin.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'overview' && <Overview />}
      {tab === 'surveys' && <SurveyList isHr={isHr} />}
      {tab === 'settings' && <Loaded query={settings}>{(s) => <Settings key={JSON.stringify(s)} settings={s} />}</Loaded>}
    </Page>
  );
}

function Overview() {
  const { t, n, date } = useI18n();
  const data = useApi<EngagementOverview>('/engagement/overview');
  return (
    <Loaded query={data}>{(o) => (
      <>
        <div className="kpis">
          <Card><span>{t('eng.openSurveys')}</span><strong>{n(o.openSurveys)}</strong></Card>
          <Card><span>{t('eng.recognitions90')}</span><strong>{n(o.recognitions)}</strong><small>{t('eng.recognisedShare', { n: o.recognisedPercent })}</small></Card>
          <Card><span>{t('eng.newSuggestions')}</span><strong><Link to="/engagement?tab=suggestions">{n(o.newSuggestions)}</Link></strong><small>{t('eng.inWork', { n: o.openSuggestions })}</small></Card>
          <Card><span>{t('eng.openActions')}</span><strong><Link to="/engagement?tab=actions">{n(o.openActions)}</Link></strong><small>{t('eng.lateN', { n: o.lateActions })}</small></Card>
        </div>
        <Card title={t('eng.closedSurveys')}>
          {o.surveys.length === 0 ? <p className="empty">{t('eng.noResults')}</p> : (
            <div className="scroll"><table><thead><tr><th>{t('eng.theSurvey')}</th><th>{t('eng.heldOn')}</th><th className="num">{t('eng.tookPart')}</th><th className="num">{t('eng.score')}</th><th className="num">{t('eng.promoters')}</th></tr></thead>
              <tbody>{[...o.surveys].reverse().map((s) => <tr key={s.id}><td><Link to={`/engagement/surveys/${s.id}/results`}><b>{s.title}</b></Link></td><td>{date(s.from)}</td><td className="num">{t('percent', { n: s.percent })}</td><td className="num">{s.score === null ? '–' : t('percent', { n: s.score })}</td><td className="num">{s.recommend === null ? '–' : `${s.recommend > 0 ? '+' : ''}${n(s.recommend)}`}</td></tr>)}</tbody></table></div>
          )}
        </Card>
        <div className="columns">
          <Card title={t('eng.byValue')}>{o.values.length === 0 ? <p className="empty">{t('eng.noRecognitions')}</p> : <ul className="bars wide-names">{o.values.map((v) => <li key={v.name}><span>{v.name}</span><i style={{ inlineSize: `${(100 * v.count) / o.values[0].count}%` }} /><b>{n(v.count)}</b></li>)}</ul>}</Card>
          <Card title={t('eng.recognisedByUnit')}><p className="hint">{t('eng.recognisedByUnitNote')}</p><ul className="bars wide-names capped">{o.departments.map((d) => <li key={d.name}><span>{d.name}</span><i style={{ inlineSize: `${(100 * d.recognised) / d.people}%` }} /><b>{t('eng.ofPeople', { n: d.recognised, of: d.people })}</b></li>)}</ul></Card>
        </div>
      </>
    )}</Loaded>
  );
}

function SurveyList({ isHr }: { isHr: boolean }) {
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const list = useApi<SurveyRow[]>('/engagement/surveys');
  const close = useSend((id: string) => api.post(`/engagement/surveys/${id}/close`, {}), (_, id) => navigate(`/engagement/surveys/${id}/results`));
  const again = useSend((id: string) => api.post<{ id: string }>(`/engagement/surveys/${id}/again`, {}), (r) => navigate(`/engagement-admin/surveys/${r.id}`));
  return (
    <Card title={t('eng.admin.surveys')} actions={isHr && <Link className="button primary" to="/engagement-admin/surveys/new">{t('eng.newSurvey')}</Link>}>
      <ErrorNote error={close.error ?? again.error} />
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('eng.noSurveysYet')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('eng.theSurvey')}</th><th>{t('eng.heldOn')}</th><th>{t('eng.tookPart')}</th><th>{t('state')}</th><th /></tr></thead>
            <tbody>
              {all.map((s) => (
                <tr key={s.id}>
                  <td>{s.state === 'Closed' ? <Link to={`/engagement/surveys/${s.id}/results`}><b>{s.title}</b></Link> : isHr ? <Link to={`/engagement-admin/surveys/${s.id}`}><b>{s.title}</b></Link> : <b>{s.title}</b>}<br /><small>{t(`eng.kind.${s.kind}`)} · {t(s.isAnonymous ? 'eng.anonymous' : 'eng.withName')}{s.repeatMonths && ` · ${t('eng.everyMonths', { n: s.repeatMonths })}`}</small></td>
                  <td>{date(s.from)}<br /><small>{t('until', { date: date(s.to) })}</small></td><td>{s.invited > 0 ? t('eng.ofPeople', { n: s.answered, of: s.invited }) : '–'}</td>
                  <td><span className={`status ${tones[s.state]}`}>{t(`eng.survey.${s.state}`)}</span></td>
                  <td className="row-actions">{isHr && s.state === 'Open' && <button className="link" disabled={close.isPending} onClick={() => close.mutate(s.id)}>{t('eng.closeNow')}</button>}{isHr && s.state === 'Closed' && <button className="link" disabled={again.isPending} onClick={() => again.mutate(s.id)}>{t('eng.askAgain')}</button>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}</Loaded>
    </Card>
  );
}

const lists = ['values', 'subjects', 'caseKinds'] as const;

function Settings({ settings }: { settings: EngagementSettings }) {
  const { t, n } = useI18n();
  const [s, setS] = useState(settings);
  const number = (form: FormData, key: string) => Number(form.get(key));
  const save = useSave((form) => api.put('/engagement/settings', {
    ...s, minimumGroup: number(form, 'minimumGroup'), thanksPerDay: number(form, 'thanksPerDay'), caseDays: number(form, 'caseDays'), reopenDays: number(form, 'reopenDays'), anonymousSuggestions: form.has('anonymousSuggestions'), anonymousCases: form.has('anonymousCases'),
  }));
  const change = (key: (typeof lists)[number], list: Listed[]) => setS({ ...s, [key]: list });
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      {lists.map((key) => (
        <Card key={key} title={t(`eng.list.${key}`)}>
          <p className="hint">{t(`eng.listNote.${key}`)}</p>
          {s[key].map((x, i) => {
            const set = (next: Partial<Listed>) => change(key, s[key].map((y, z) => (z === i ? { ...y, ...next } : y)));
            return (
              <div key={i} className="option">
                <input aria-label={`${t('nameEn')} ${n(i + 1)}`} placeholder={t('nameEn')} required maxLength={100} value={x.name} onChange={(e) => set({ name: e.target.value })} />
                <input aria-label={`${t('nameBn')} ${n(i + 1)}`} placeholder={t('nameBn')} lang="bn" maxLength={100} value={x.nameBn ?? ''} onChange={(e) => set({ nameBn: e.target.value || null })} />
                {x.code ? <label className="check"><input type="checkbox" checked={!x.isRetired} onChange={(e) => set({ isRetired: !e.target.checked })} />{t('eng.offered')}</label> : <button type="button" className="link" onClick={() => change(key, s[key].filter((_, y) => y !== i))}>{t('remove')}</button>}
              </div>
            );
          })}
          <button type="button" className="link" onClick={() => change(key, [...s[key], { code: '', name: '', nameBn: null, isRetired: false }])}>{t('eng.addEntry')}</button>
        </Card>
      ))}
      <Card title={t('eng.rules')}>
        <div className="form">
          <Field label={t('eng.minimumGroup')}><input name="minimumGroup" type="number" min={3} max={50} required defaultValue={s.minimumGroup} /></Field>
          <Field label={t('eng.thanksPerDay')}><input name="thanksPerDay" type="number" min={1} max={100} required defaultValue={s.thanksPerDay} /></Field>
          <Field label={t('eng.caseDays')}><input name="caseDays" type="number" min={1} max={365} required defaultValue={s.caseDays} /></Field>
          <Field label={t('eng.reopenDays')}><input name="reopenDays" type="number" min={1} max={90} required defaultValue={s.reopenDays} /></Field>
          <div className="wide"><Check name="anonymousSuggestions" on={s.anonymousSuggestions}>{t('eng.anonymousSuggestions')}</Check><Check name="anonymousCases" on={s.anonymousCases}>{t('eng.anonymousCases')}</Check></div>
        </div>
        <p className="hint">{t('eng.minimumGroupNote')}</p>
        <p className="hint">{t('eng.handlersNote')}</p>
        <ErrorNote error={save.error} />
        <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
      </Card>
    </form>
  );
}
