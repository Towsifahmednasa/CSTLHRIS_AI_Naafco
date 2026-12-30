import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type CatalogueCourse, type CertificateState, type EmployeeTraining, type Me, type MyExam, type MyTraining, type TrainingPeople } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Field, FormDialog, Loaded, Page, Pager, Tabs, today, useDelayed, useMessage, useSave, useSend } from '../ui';

type Tab = 'mine' | 'catalogue' | 'exams' | 'people';

export function Training({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const names = [['mine', t('lms.mine')], ['catalogue', t('lms.catalogue')], ['exams', t('lms.exams')], ...(me.isManager ? [['people', t('myTeam')]] : [])] as [Tab, string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? 'mine';
  return (
    <Page title={t('training')} note={t('trainingNote')}>
      <Tabs names={names} current={tab} onChange={(next) => setParams(next === 'mine' ? {} : { tab: next }, { replace: true })} />
      {tab === 'mine' && <Mine />}
      {tab === 'catalogue' && <Catalogue />}
      {tab === 'exams' && <MyExams />}
      {tab === 'people' && <People team />}
    </Page>
  );
}

/** A length in the words of the screen: 45 minutes, 1 h 30 min. */
export function useLength() {
  const { t } = useI18n();
  return (minutes: number) => (minutes < 60 ? t('minutesLong', { n: minutes }) : minutes % 60 === 0 ? t('lms.hoursLong', { n: minutes / 60 }) : t('hoursMinutes', { h: Math.floor(minutes / 60), m: minutes % 60 }));
}

export function Progress({ percent }: { percent: number }) {
  const { t } = useI18n();
  return <span className="progress"><i><i style={{ inlineSize: `${percent}%` }} /></i>{t('percent', { n: percent })}</span>;
}

const certificateTones: Record<CertificateState, string> = { Waiting: 'wait', Valid: 'good', Revoked: 'bad', Expired: 'bad' };
export function CertificateStatus({ value }: { value: CertificateState }) {
  const { t } = useI18n();
  return <span className={`status ${certificateTones[value]}`}>{t(`lms.certificate.${value}`)}</span>;
}

export function DueStatus({ due, isLate }: { due: string | null; isLate: boolean }) {
  const { t, date } = useI18n();
  if (!due) return <span className="status">{t('lms.noLastDay')}</span>;
  return <span className={`status ${isLate ? 'bad' : due <= addDays(today(), 7) ? 'wait' : ''}`}>{t(isLate ? 'lms.lateSince' : 'until', { date: date(due) })}</span>;
}

function Mine() {
  const { t, date } = useI18n();
  const length = useLength();
  const list = useApi<MyTraining[]>('/training/mine');
  return (
    <Loaded query={list}>{(all) => {
      const [open, done] = [all.filter((x) => x.state === 'Open'), all.filter((x) => x.state === 'Done')];
      return (
        <>
          <Card title={t('lms.toLearn')}>
            {open.length === 0 ? <p className="empty">{t('lms.nothingOpen')}</p> : (
              <ul className="requests">
                {open.map((x) => (
                  <li key={x.id}>
                    <Link to={`/training/learn/${x.id}`}>{x.title}</Link>
                    <span>{x.category} · {length(x.minutes)}{x.isMandatory && ` · ${t('lms.mandatory')}`}{(x.cause === 'NewVersion' || x.cause === 'Renewal') && ` · ${t(`lms.cause.${x.cause}`)}`}</span>
                    {x.isLearnt ? <Link to="/training?tab=exams">{t('lms.examLeft')}</Link> : x.after.length > 0 ? <span>{t('lms.after', { names: x.after.join(', ') })}</span> : <Progress percent={x.percent} />}
                    <DueStatus due={x.due} isLate={x.isLate} />
                  </li>
                ))}
              </ul>
            )}
          </Card>
          {done.length > 0 && (
            <Card title={t('lms.finished')}>
              <ul className="requests">
                {done.map((x) => (
                  <li key={x.id}><Link to={`/training/learn/${x.id}`}>{x.title}</Link><span>{t('doneOn', { date: date(x.doneOn!) })}{x.validUntil && ` · ${t('lms.countsUntil', { date: date(x.validUntil) })}`}</span>
                    {x.certificate && x.certificate !== 'Waiting' && <Link to={`/training/certificates/${x.certificateId}`}>{t('lms.certificate')}</Link>}
                    {x.certificate && <CertificateStatus value={x.certificate} />}</li>
                ))}
              </ul>
            </Card>
          )}
        </>
      );
    }}</Loaded>
  );
}

function Catalogue() {
  const { t } = useI18n();
  const length = useLength();
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const list = useApi<CatalogueCourse[]>('/training/catalogue');
  const start = useSend((id: string) => api.post<{ id: string }>(`/training/catalogue/${id}/start`, {}), ({ id }) => navigate(`/training/learn/${id}`));
  const fits = (c: CatalogueCourse) => [c.title, c.category, ...c.skills].some((x) => x.toLowerCase().includes(search.trim().toLowerCase()));
  return (
    <Loaded query={list}>{(all) => (
      <>
        <div className="filters"><Field label={t('lms.searchTraining')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field></div>
        <ErrorNote error={start.error} />
        {all.filter(fits).length === 0 && <p className="card empty">{t('lms.catalogueEmpty')}</p>}
        <div className="courses">
          {all.filter(fits).map((c) => (
            <section key={c.id} className="card">
              <small>{c.category}</small>
              <h2>{c.title}</h2>
              {c.helps.length > 0 && <p><span className="status info">{t('lms.helpsYou', { names: c.helps.join(', ') })}</span></p>}
              <p className="long">{c.about}</p>
              <p className="hint">{length(c.minutes)}{c.givesCertificate && ` · ${t('lms.withCertificate')}`}{c.skills.length > 0 && ` · ${c.skills.join(', ')}`}</p>
              <div className="actions">
                {c.state === 'Open' ? <Link className="button primary" to={`/training/learn/${c.enrolmentId}`}>{t('lms.goOn')}</Link> : (
                  <button className={c.state ? undefined : 'primary'} disabled={start.isPending} onClick={() => start.mutate(c.id)}>{t(c.state ? 'lms.learnOnceMore' : 'lms.begin')}</button>
                )}
                {c.state === 'Done' && <span className="status good">{t('lms.finished')}</span>}
              </div>
            </section>
          ))}
        </div>
      </>
    )}</Loaded>
  );
}

function MyExams() {
  const { t, time } = useI18n();
  const length = useLength();
  const navigate = useNavigate();
  const [asking, setAsking] = useState<MyExam>();
  const list = useApi<MyExam[]>('/exams/mine', true, 60);
  const start = useSend((id: string) => api.post<{ id: string }>(`/exams/schedules/${id}/start`, {}), ({ id }) => navigate(`/training/exam/${id}`));
  return (
    <Card title={t('lms.exams')}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.noExams')}</p> : (
        <ul className="requests">
          {all.map((x) => (
            <li key={x.id}>
              <b>{x.title}</b>
              <span>{t('lms.questionsN', { n: x.questions })} · {length(x.minutes)} · {t('lms.passFrom', { n: x.passPercent })} · {t('lms.attemptsLeft', { n: x.attemptsLeft })}</span>
              <span>{time(x.from)} – {x.to ? time(x.to) : t('noEnd')}</span>
              {x.runningId ? <Link className="button primary last" to={`/training/exam/${x.runningId}`}>{t('lms.goOn')}</Link>
                : x.reason === null ? <button className="primary last" onClick={() => setAsking(x)}>{t('lms.beginExam')}</button>
                : <span className={`status ${x.reason === 'Passed' ? 'good' : x.reason === 'Used' || x.reason === 'Closed' ? 'bad' : 'wait'}`}>{x.reason === 'Wait' ? t('lms.waitUntil', { time: time(x.waitUntil!) }) : t(`lms.reason.${x.reason}`)}</span>}
              {x.reason === 'Content' && x.enrolmentId && <Link to={`/training/learn/${x.enrolmentId}`}>{t('lms.toContent')}</Link>}
              {x.attempts.length > 0 && (
                <div className="given"><small>{x.attempts.map((a, i) => (
                  <span key={a.id}>{i > 0 && ' · '}<Link to={`/training/results/${a.id}`}>{t('lms.attemptN', { n: a.number })}</Link>{': '}{a.percent === null ? t('lms.reason.Marking') : `${t('percent', { n: a.percent })} ${t(a.isPassed ? 'lms.passed' : 'lms.notPassed')}`}</span>
                ))}</small></div>
              )}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {asking && (
        <FormDialog title={asking.title} submit={t('lms.beginNow')} onClose={() => { setAsking(undefined); start.reset(); }} error={start.error} busy={start.isPending} onSubmit={() => start.mutate(asking.id)}>
          <ul className="criteria wide">
            <li>{t('lms.rule.time', { time: length(asking.minutes), n: asking.questions })}</li>
            <li>{t('lms.rule.saved')}</li>
            <li>{t('lms.rule.pass', { n: asking.passPercent })} {t('lms.attemptsLeft', { n: asking.attemptsLeft })}.</li>
            {asking.wrongPercent > 0 && <li>{t('lms.rule.wrong', { n: asking.wrongPercent })}</li>}
            <li>{t('lms.rule.away')}</li>
          </ul>
          {asking.instructions && <p className="wide long">{asking.instructions}</p>}
        </FormDialog>
      )}
    </Card>
  );
}

type Row = TrainingPeople['items'][number];
const standings = ['Open', 'Late', 'Done', 'Ending'] as const;

/** Who has which training, and how far. A manager sees the team, a trainer everybody. */
export function People({ team = false }: { team?: boolean }) {
  const { t, date } = useI18n();
  const [params, setParams] = useSearchParams();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [judging, setJudging] = useState<Row>();
  const [changing, setChanging] = useState<Row>();
  const get = (key: string) => params.get(key) ?? '';
  const set = (key: string, value: string) => { params.set(key, value); if (!value) params.delete(key); setParams(params, { replace: true }); setPage(1); };
  const late = useDelayed(search);
  useEffect(() => setPage(1), [late]);
  const query = new URLSearchParams(Object.entries({ team: String(team), courseId: get('course'), unitId: get('unit'), standing: get('standing'), search: late }).filter(([, v]) => v)).toString();
  const list = useApi<TrainingPeople>(`/training/people?${query}&page=${page}`);
  return (
    <Card title={t('lms.whoLearns')} actions={<button onClick={() => download(`/training/people.xlsx?${query}`, 'trainings.xlsx')}>{t('excel')}</button>}>
      <div className="filters">
        <Field label={t('nameOrId')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label={t('lms.course')}><select value={get('course')} onChange={(e) => set('course', e.target.value)}><option value="">{t('all')}</option>{list.data?.courses.map((c) => <option key={c.id} value={c.id}>{c.title}</option>)}</select></Field>
        {!team && <Field label={t('department')}><select value={get('unit')} onChange={(e) => set('unit', e.target.value)}><option value="">{t('all')}</option>{list.data?.units.map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}</select></Field>}
        <Field label={t('state')}><select value={get('standing')} onChange={(e) => set('standing', e.target.value)}><option value="">{t('all')}</option>{standings.map((s) => <option key={s} value={s}>{t(`lms.standing.${s}`)}</option>)}</select></Field>
      </div>
      <Loaded query={list}>{(p) => p.items.length === 0 ? <p className="empty">{t('lms.nobodyHere')}</p> : (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('employee')}</th><th>{t('lms.course')}</th><th>{t('lms.progress')}</th><th>{t('state')}</th><th>{t('lms.effect')}</th><th /></tr></thead>
              <tbody>
                {p.items.map((r) => (
                  <tr key={r.id}>
                    <td><b>{r.fullName}</b><br /><small>{r.employeeNo} · {r.department}</small></td><td>{r.course}</td>
                    <td>{r.state === 'Done' ? t('doneOn', { date: date(r.doneOn!) }) : r.isLearnt ? t('lms.examLeft') : <Progress percent={r.percent} />}</td>
                    <td>{r.state === 'Open' ? <DueStatus due={r.due} isLate={r.isLate} /> : <span className={`status ${r.validUntil && r.validUntil < today() ? 'bad' : 'good'}`}>{r.validUntil ? t('lms.countsUntil', { date: date(r.validUntil) }) : t('lms.finished')}</span>}</td>
                    <td>{r.effect ? <><Stars value={r.effect} />{r.effectNote && <><br /><small>{r.effectNote}</small></>}</> : '–'}</td>
                    <td className="row-actions">{r.canJudge && <button className="link" onClick={() => setJudging(r)}>{t('lms.sayEffect')}</button>}{!team && r.state === 'Open' && <button className="link" onClick={() => setChanging(r)}>{t('edit')}</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager total={p.total} size={p.pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {judging && <StarsDialog title={`${judging.fullName}: ${judging.course}`} note={t('lms.effectNote')} path={`/training/enrolments/${judging.id}/effect`} stars={judging.effect} text={judging.effectNote} onClose={() => setJudging(undefined)} />}
      {changing && <ChangeDialog row={changing} onClose={() => setChanging(undefined)} />}
    </Card>
  );
}

function ChangeDialog({ row, onClose }: { row: Row; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((body: object) => api.put(`/training/enrolments/${row.id}`, body), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={`${row.fullName}: ${row.course}`} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate({ due: form.get('due'), cancel: false })}>
      <Field label={t('lms.lastDay')}><input name="due" type="date" required min={today()} defaultValue={row.due ?? ''} /></Field>
      <p className="wide hint">{t('lms.takeOffNote')}</p>
      <button type="button" className="danger fit" disabled={send.isPending} onClick={() => send.mutate({ due: null, cancel: true })}>{t('lms.takeOff')}</button>
    </FormDialog>
  );
}

export function Stars({ value }: { value: number }) {
  const { t } = useI18n();
  return <span className="stars" role="img" aria-label={t('lms.starsN', { n: value })}>{'★'.repeat(Math.round(value))}<i>{'★'.repeat(5 - Math.round(value))}</i></span>;
}

export function StarsDialog({ title, note, path, stars, text, noteAs = 'text', onClose }: { title: string; note: string; path: string; stars: number | null; text: string | null; noteAs?: 'text' | 'note'; onClose: () => void }) {
  const { t } = useI18n();
  const [value, setValue] = useState(stars ?? 0);
  const save = useSave((form) => api.post(path, { stars: value, [noteAs]: form.get('text') || null }), onClose);
  return (
    <FormDialog title={title} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || value === 0} onSubmit={(form) => save.mutate(form)}>
      <p className="wide hint">{note}</p>
      <div className="wide star-choice">{[1, 2, 3, 4, 5].map((s) => <button key={s} type="button" aria-label={t('lms.starsN', { n: s })} aria-pressed={s === value} className={s <= value ? 'on' : undefined} onClick={() => setValue(s)}>★</button>)}</div>
      <div className="wide"><Field label={t('note')}><input name="text" maxLength={200} defaultValue={text ?? ''} /></Field></div>
    </FormDialog>
  );
}

/** For the page of one employee. */
export function EmployeeTrainings({ id }: { id: string }) {
  const { t, date } = useI18n();
  const list = useApi<EmployeeTraining[]>(`/training/employees/${id}`);
  return (
    <Card title={t('training')}>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('lms.nobodyHere')}</p> : (
        <ul className="requests">
          {all.map((x) => (
            <li key={x.id}><b>{x.title}</b>{x.doneOn && <span>{t('doneOn', { date: date(x.doneOn) })}{x.validUntil && ` · ${t('lms.countsUntil', { date: date(x.validUntil) })}`}</span>}
              {x.certificateId && <Link to={`/training/certificates/${x.certificateId}`}>{t('lms.certificate')}</Link>}
              {x.certificate ? <CertificateStatus value={x.certificate} /> : x.state === 'Done' ? <span className="status good">{t('lms.finished')}</span> : <DueStatus due={x.due} isLate={x.isLate} />}</li>
          ))}
        </ul>
      )}</Loaded>
    </Card>
  );
}
