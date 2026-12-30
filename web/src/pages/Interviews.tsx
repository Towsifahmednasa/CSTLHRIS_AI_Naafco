import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { api, download, useApi, type MyInterview, type Questions, type Recommendation } from '../api';
import { saveAppointment } from '../calendar';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, FormDialog, Loaded, Page, useMessage, useSend } from '../ui';

export function Interviews() {
  const { t } = useI18n();
  const interviews = useApi<MyInterview[]>('/recruitment/interviews/mine');
  const [scoring, setScoring] = useState<MyInterview>();
  return (
    <Page title={t('interviews')} note={t('interviewsNote')}>
      <Loaded query={interviews}>{(rows) => rows.length === 0 ? <Card><p className="empty">{t('nothingWaiting')}</p></Card>
        : rows.map((i) => <InterviewCard key={i.id} interview={i} onScore={() => setScoring(i)} />)}</Loaded>
      {scoring && <ScoreDialog interview={scoring} onClose={() => setScoring(undefined)} />}
    </Page>
  );
}

function InterviewCard({ interview: i, onScore }: { interview: MyInterview; onScore: () => void }) {
  const { t, time } = useI18n();
  const cv = useSend(() => download(`/recruitment/applications/${i.applicationId}/cv`, i.cv!));
  const assistant = useApi<{ isSetUp: boolean }>('/assistant');
  const draft = useMutation({ mutationFn: () => api.post<Questions>(`/recruitment/applications/${i.applicationId}/questions/draft`, {}) });
  return (
    <Card title={`${i.candidate} · ${i.position}`} actions={
      <div className="actions">
        {i.cv && <button onClick={() => cv.mutate(undefined)}>{t('openCv')}</button>}
        {!i.scoredAt && assistant.data?.isSetUp && <button disabled={draft.isPending} onClick={() => draft.mutate()}>{draft.isPending ? t('thinking') : t('draftQuestions')}</button>}
        {!i.scoredAt && <button onClick={() => saveAppointment(`${i.candidate} · ${i.position}`, i.at, i.minutes, i.place)}>{t('toCalendar')}</button>}
        {!i.scoredAt && <button className="primary" onClick={onScore}>{t('giveResult')}</button>}
      </div>
    }>
      <ErrorNote error={cv.error ?? draft.error} />
      <p>{i.round && `${i.round} · `}{time(i.at)} · {t('minutesLong', { n: i.minutes })}{i.place && <> · <bdi>{i.place}</bdi></>}</p>
      <h3>{t('criteria')}</h3>
      <ul className="criteria">
        {i.criteria.map((c, index) => (
          <li key={c.text}>
            {c.text} {c.required && <span className="status wait">{t('required')}</span>}{typeof i.ratings[index] === 'number' && <b> {t('ofFive', { n: i.ratings[index] })}</b>}
            {draft.data?.questions[index] && <p><b>{draft.data.questions[index].question}</b><br /><small>{draft.data.questions[index].goodAnswer}</small></p>}
          </li>
        ))}
      </ul>
      {draft.data && <p className="hint">{t('questionsNote')}</p>}
      {i.recommendation && <><h3>{t('result')}</h3><p>{t(i.recommendation)}. {i.comment}</p></>}
    </Card>
  );
}

function ScoreDialog({ interview, onClose }: { interview: MyInterview; onClose: () => void }) {
  const { t, n } = useI18n();
  const message = useMessage();
  const [ratings, setRatings] = useState<(number | null)[]>(interview.criteria.map(() => null));
  const send = useSend((form: FormData) => api.put(`/recruitment/interviews/${interview.id}/score`, { ...Object.fromEntries(form), ratings }), () => {
    message(t('saved'));
    onClose();
  });
  return (
    <FormDialog title={interview.candidate} submit={t('save')} onSubmit={(form) => send.mutate(form)} onClose={onClose} error={send.error} busy={send.isPending}>
      <fieldset className="wide">
        <legend>{t('rateNote')}</legend>
        {interview.criteria.map((c, index) => (
          <div key={c.text} className="rate" role="group" aria-label={c.text}>
            <span>{c.text}</span>
            {[1, 2, 3, 4, 5].map((r) => (
              <button key={r} type="button" aria-pressed={ratings[index] === r} onClick={() => setRatings(ratings.map((x, i) => (i === index ? (x === r ? null : r) : x)))}>{n(r)}</button>
            ))}
          </div>
        ))}
      </fieldset>
      <Field label={t('result')}>
        <select name="recommendation" required>
          <option value="">{t('choose')}</option>
          {(['Yes', 'Unsure', 'No'] as Recommendation[]).map((r) => <option key={r} value={r}>{t(r)}</option>)}
        </select>
      </Field>
      <div className="wide"><Field label={t('whyResult')}><textarea name="comment" required maxLength={2000} /></Field></div>
      <p className="hint wide">{t('scoreFinal')}</p>
    </FormDialog>
  );
}
