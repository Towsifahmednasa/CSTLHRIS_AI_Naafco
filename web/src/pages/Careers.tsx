import { useMutation } from '@tanstack/react-query';
import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { Link, Route, Routes, useParams } from 'react-router-dom';
import { api, useApi, type CandidateStatus, type CareerPage, type OpenJob } from '../api';
import { LanguageChoice } from '../App';
import { saveAppointment } from '../calendar';
import { useI18n } from '../i18n';
import { useMoreFactsIn } from '../more';
import { ErrorNote, Facts, Field, Loaded, useFreshNames } from '../ui';
import { Criteria } from './Approvals';

/** The only pages that anybody can open without signing in. */
export function Careers() {
  useFreshNames();
  return (
    <Routes>
      <Route path="/:company/status" element={<StatusPage />} />
      <Route path="/:company/:number?" element={<JobPages />} />
    </Routes>
  );
}

function Frame({ company, title, children }: { company: string; title: string; children: ReactNode }) {
  const { t } = useI18n();
  const { company: key } = useParams();
  useEffect(() => { document.title = `${title} · ${company}`; }, [title, company]);
  return (
    <div className="careers">
      <header><Link to={`/careers/${key}`}><b>{company || t('careers')}</b></Link><Link to={`/careers/${key}/status`}>{t('followApplication')}</Link><LanguageChoice /></header>
      <main>{children}</main>
    </div>
  );
}

function JobPages() {
  const { company, number } = useParams();
  const { t, date } = useI18n();
  const page = useApi<CareerPage>(`/careers/${company}`);
  if (page.error) return <Frame company="" title={t('careers')}><p className="card empty">{t('careersClosed')}</p></Frame>;
  return (
    <Loaded query={page}>{(p) => {
      const job = p.jobs.find((j) => j.number === number);
      if (job) return <Frame company={p.company} title={job.position}><JobPage key={job.id} currency={p.currency} job={job} company={company!} name={p.company} /></Frame>;
      return (
        <Frame company={p.company} title={t('careers')}>
          <h1>{t('careersAt', { company: p.company })}</h1>
          {number && <p className="notice">{t('jobGone')}</p>}
          {p.intro && <p className="long">{p.intro}</p>}
          <h2>{t('openJobs')}</h2>
          {p.jobs.length === 0 && <p className="card empty">{t('noJobs')}</p>}
          <ul>
            {p.jobs.map((j) => (
              <li key={j.id}>
                <Link className="card job" to={`/careers/${company}/${j.number}`}><b>{j.position}</b><span>{[j.department, j.place, t('until', { date: date(j.until) })].filter(Boolean).join(' · ')}</span></Link>
              </li>
            ))}
          </ul>
        </Frame>
      );
    }}</Loaded>
  );
}

/** The job once more, in the words that search engines read. */
function JobData({ job: j, name }: { job: OpenJob; name: string }) {
  const data = {
    '@context': 'https://schema.org/', '@type': 'JobPosting', title: j.position, description: [j.description, ...j.criteria.map((c) => `- ${c.text}`)].join('\n').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/\n/g, '<br>'),
    identifier: { '@type': 'PropertyValue', name, value: j.number }, datePosted: j.since, validThrough: `${j.until}T23:59:59`, totalJobOpenings: j.seats, directApply: true,
    hiringOrganization: { '@type': 'Organization', name }, jobLocation: { '@type': 'Place', address: { '@type': 'PostalAddress', addressLocality: j.place ?? undefined } },
  };
  // "<" is written in another way, so that no text can end the element.
  return <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: JSON.stringify(data).replace(/</g, '\\u003c') }} />;
}

function JobPage({ job: j, currency, company, name }: { currency: string; job: OpenJob; company: string; name: string }) {
  const { t, n, date, money } = useI18n();
  const more = useMoreFactsIn((value) => money(value, currency));
  const send = useMutation({ mutationFn: (form: FormData) => api.post<{ code: string }>(`/careers/${company}/${j.number}/applications`, form) });
  const submit = (event: FormEvent<HTMLFormElement>) => { event.preventDefault(); send.mutate(new FormData(event.currentTarget)); };
  return (
    <>
      <JobData job={j} name={name} />
      <h1>{j.position}</h1>
      <Facts items={[[t('department'), j.department], [t('place'), j.place], [t('seatsWanted'), n(j.seats)], [t('applyBy'), date(j.until)], ...more('reqMore', { ...j.more, showsSalary: false })]} />
      <h2>{t('jobDescription')}</h2><p className="long">{j.description}</p>
      <h2>{t('whatWeLookFor')}</h2><Criteria list={j.criteria} />
      {send.data ? (
        <section className="card" role="status">
          <h2>{t('applicationReceived')}</h2>
          <p>{t('keepCode')}</p>
          <p className="code"><bdi>{send.data.code}</bdi></p>
          <p className="hint">{t('appliedBefore')}</p>
          <Link className="button" to={`/careers/${company}/status`}>{t('followApplication')}</Link>
        </section>
      ) : (
        <form className="card" onSubmit={submit}>
          <h2>{t('applyNow')}</h2>
          <div className="form">
            <Field label={t('fullName')}><input name="fullName" required maxLength={200} autoComplete="name" /></Field>
            <Field label={t('email')}><input name="email" type="email" required maxLength={200} autoComplete="email" /></Field>
            <Field label={t('phone')}><input name="phone" type="tel" maxLength={200} autoComplete="tel" /></Field>
            <Field label={t('cv')}><input name="cv" type="file" required accept=".pdf,.docx" /></Field>
            <div className="wide"><Field label={t('coverMessage')}><textarea name="message" maxLength={4000} /></Field></div>
            {/* Hidden from people. A program that fills it in is refused. */}
            <input className="trap" name="website" tabIndex={-1} autoComplete="off" aria-hidden="true" />
            <label className="wide"><input name="consent" type="checkbox" value="true" required />{t('ownConsent', { company: name })}</label>
          </div>
          <ErrorNote error={send.error} />
          <div className="actions end"><button className="primary" disabled={send.isPending}>{t('sendApplication')}</button></div>
        </form>
      )}
    </>
  );
}

function StatusPage() {
  const { company } = useParams();
  const { t, date, time } = useI18n();
  const [proof, setProof] = useState<{ email: string; code: string }>();
  const status = useMutation({ mutationFn: (p: { email: string; code: string }) => api.post<CandidateStatus>(`/careers/${company}/status`, p), onSuccess: (_, p) => setProof(p) });
  const write = useMutation({ mutationFn: (text: string) => api.post(`/careers/${company}/message`, { ...proof, text }) });
  const withdraw = useMutation({ mutationFn: () => api.post(`/careers/${company}/withdraw`, proof), onSuccess: () => status.mutate(proof!) });
  const choose = useMutation({ mutationFn: (at: string) => api.post(`/careers/${company}/time`, { ...proof, at }), onSettled: () => status.mutate(proof!) });
  const [leaving, setLeaving] = useState(false);
  const s = status.data;
  return (
    <Frame company="" title={t('followApplication')}>
      <h1>{t('followApplication')}</h1>
      <form className="card" onSubmit={(event) => {
        event.preventDefault();
        const form = new FormData(event.currentTarget);
        status.mutate({ email: String(form.get('email')), code: String(form.get('code')) });
      }}>
        <div className="form">
          <Field label={t('email')}><input name="email" type="email" required autoComplete="email" /></Field>
          <Field label={t('applicationCode')}><input name="code" required maxLength={20} autoComplete="off" autoCapitalize="characters" /></Field>
        </div>
        {status.error && <p className="error" role="alert">{t('codeWrong')}</p>}
        <div className="actions end"><button className="primary" disabled={status.isPending}>{t('show')}</button></div>
      </form>
      {s && proof && (
        <section className="card">
          <h2>{s.position}</h2>
          <p><span className={`status ${s.step === 'Hired' ? 'good' : s.isActive ? 'wait' : ''}`}>{t(`step.${s.step}`)}</span></p>
          <Facts items={[[t('number'), s.number], [t('appliedAt'), time(s.appliedAt)], [t('keepUntil'), date(s.keepUntil)]]} />
          <ErrorNote error={choose.error} />
          {s.choice && (
            <>
              <h3>{t('chooseTime')}</h3>
              <p>{t('chooseTimeNote', { n: s.choice.minutes })}{s.choice.place && <> <bdi>{s.choice.place}</bdi></>}</p>
              {s.choice.times.length === 0 ? <p className="notice">{t('noTimesLeft')}</p>
                : <div className="actions">{s.choice.times.map((at) => <button key={at} disabled={choose.isPending || status.isPending} onClick={() => choose.mutate(at)}>{time(at)}</button>)}</div>}
            </>
          )}
          {s.interviews.length > 0 && <><h3>{t('Interview')}</h3><ul className="requests">{s.interviews.map((i) => <li key={i.at}><b>{time(i.at)}</b><span>{t('minutesLong', { n: i.minutes })}</span><bdi>{i.place}</bdi> <button className="link" onClick={() => saveAppointment(s.position, i.at, i.minutes, i.place)}>{t('toCalendar')}</button></li>)}</ul></>}
          {s.tests.length > 0 && <><h3>{t('tests')}</h3><ul className="requests">{s.tests.map((x) => <li key={x.title}><b>{x.title}</b>{x.dueOn && <span>{t('until', { date: date(x.dueOn) })}</span>}<span className="long">{x.instructions}</span></li>)}</ul></>}
          {s.isActive && (
            <>
              <h3>{t('writeToUs')}</h3>
              {write.isSuccess ? <p role="status">{t('messageSent')}</p> : (
                <form onSubmit={(event) => { event.preventDefault(); write.mutate(String(new FormData(event.currentTarget).get('text'))); }}>
                  <textarea name="text" required maxLength={2000} aria-label={t('writeToUs')} placeholder={t('writeToUsNote')} />
                  <ErrorNote error={write.error} />
                  <div className="actions end"><button disabled={write.isPending}>{t('send')}</button></div>
                </form>
              )}
              <ErrorNote error={withdraw.error} />
              {leaving ? (
                <div className="notice"><p>{t('leaveNote')}</p><div className="actions">
                  <button className="danger" disabled={withdraw.isPending} onClick={() => withdraw.mutate()}>{t('withdrawApplication')}</button><button onClick={() => setLeaving(false)}>{t('cancel')}</button>
                </div></div>
              ) : <div className="actions end"><button className="danger" onClick={() => setLeaving(true)}>{t('withdrawApplication')}</button></div>}
            </>
          )}
        </section>
      )}
    </Frame>
  );
}
