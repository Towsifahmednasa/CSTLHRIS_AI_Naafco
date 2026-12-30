import { useState } from 'react';
import { api, useApi, type OpenJob, type Referral } from '../api';
import { useI18n } from '../i18n';
import { Card, Field, FormDialog, Loaded, Page, useMessage, useSend } from '../ui';
import { Criteria } from './Approvals';

/** Published jobs for colleagues, and the people they have suggested. */
export function Jobs() {
  const { t, date } = useI18n();
  const [suggesting, setSuggesting] = useState<OpenJob>();
  const jobs = useApi<OpenJob[]>('/recruitment/jobs');
  const referrals = useApi<Referral[]>('/recruitment/referrals');
  return (
    <Page title={t('jobs')} note={t('jobsNote')}>
      <Loaded query={jobs}>{(rows) => rows.length === 0 ? <Card><p className="empty">{t('noJobs')}</p></Card> : rows.map((j) => (
        <Card key={j.id} title={j.position} actions={<button onClick={() => setSuggesting(j)}>{t('suggest')}</button>}>
          <p className="hint">{[j.department, j.place, t('seatsOpen', { n: j.seats }), t('until', { date: date(j.until) })].filter(Boolean).join(' · ')}</p>
          <details><summary>{t('jobDescription')}</summary><p className="long">{j.description}</p><h3>{t('criteria')}</h3><Criteria list={j.criteria} /></details>
        </Card>
      ))}</Loaded>
      {!!referrals.data?.length && (
        <Card title={t('mySuggestions', { n: referrals.data.length })}>
          <ul className="requests">{referrals.data.map((r) => <li key={r.id}><b>{r.fullName}</b><span>{r.position}</span><span className="status">{t(`step.${r.step}`)}</span></li>)}</ul>
        </Card>
      )}
      {suggesting && <SuggestDialog job={suggesting} onClose={() => setSuggesting(undefined)} />}
    </Page>
  );
}

function SuggestDialog({ job, onClose }: { job: OpenJob; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((form: FormData) => api.post(`/recruitment/jobs/${job.id}/referrals`, form), () => { message(t('messageSent')); onClose(); });
  return (
    <FormDialog title={`${t('suggest')}: ${job.position}`} submit={t('send')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error} busy={send.isPending}>
      <Field label={t('fullName')}><input name="fullName" required maxLength={200} /></Field>
      <Field label={t('email')}><input name="email" type="email" required maxLength={200} /></Field>
      <Field label={t('phone')}><input name="phone" type="tel" maxLength={200} /></Field>
      <Field label={t('cv')}><input name="cv" type="file" accept=".pdf,.docx" /></Field>
      <div className="wide"><Field label={t('whySuggest')}><textarea name="message" maxLength={4000} /></Field></div>
      <label className="wide"><input name="consent" type="checkbox" value="true" required />{t('consent')}</label>
    </FormDialog>
  );
}
