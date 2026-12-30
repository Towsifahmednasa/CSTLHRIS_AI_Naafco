import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, download, exitCauses, exitTopics, useApi, type ExitCause, type ExitSummary, type ExitTalk } from '../api';
import { Bars } from '../chart';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, today, useSave, useSend } from '../ui';

/** Why this person leaves, for HR and for the person. */
export function ExitTab({ id }: { id: string }) {
  const { t, n, date } = useI18n();
  const talk = useApi<ExitTalk>(`/employees/${id}/exit`);
  const [writing, setWriting] = useState(false);
  const yes = (value: boolean | null) => value === null ? null : t(value ? 'yes' : 'no');
  return (
    <Loaded query={talk}>{(x) => (
      <Card title={t('exit.title')} actions={x.canWrite && <button className={x.answers ? undefined : 'primary'} onClick={() => setWriting(true)}>{t(x.answers ? 'edit' : 'exit.write')}</button>}>
        <p className="hint">{t('exit.note')}</p>
        {!x.answers ? <p className="empty">{t('exit.notYet')}</p> : (
          <>
            <Facts items={[
              [t('exit.main'), <b>{t(`exit.cause.${x.answers.main}`)}</b>], [t('exit.others'), x.answers.others.map((c) => t(`exit.cause.${c}`)).join(', ')],
              ...exitTopics.map((k): [string, string | null] => [t(`exit.topic.${k}`), x.answers!.ratings[k] ? t('exit.of5', { n: n(x.answers!.ratings[k]) }) : null]),
              [t('exit.recommend'), yes(x.answers.wouldRecommend)], [t('exit.return'), yes(x.answers.wouldReturn)], [t('exit.next'), x.answers.nextEmployer],
            ]} />
            {(['liked', 'toImprove', 'other'] as const).filter((k) => x.answers![k]).map((k) => <div key={k}><h3>{t(`exit.${k}`)}</h3><p className="pre">{x.answers![k]}</p></div>)}
            <p className="hint">{t('exit.heldBy', { name: x.byName ?? '', date: date(x.heldOn!) })}</p>
          </>
        )}
        {writing && <ExitDialog id={id} talk={x} onClose={() => setWriting(false)} />}
      </Card>
    )}</Loaded>
  );
}

function ExitDialog({ id, talk: { answers: a }, onClose }: { id: string; talk: ExitTalk; onClose: () => void }) {
  const { t, n } = useI18n();
  const [main, setMain] = useState<ExitCause | ''>(a?.main ?? '');
  const bool = (value: FormDataEntryValue | null) => value === 'yes' ? true : value === 'no' ? false : null;
  const save = useSave((form) => api.put(`/employees/${id}/exit`, {
    main, others: form.getAll('others'), ratings: Object.fromEntries(exitTopics.filter((k) => form.get(`rate.${k}`)).map((k) => [k, Number(form.get(`rate.${k}`))])),
    wouldRecommend: bool(form.get('recommend')), wouldReturn: bool(form.get('return')), nextEmployer: form.get('next'), liked: form.get('liked'), toImprove: form.get('toImprove'), other: form.get('other'),
  }), onClose);
  const yesNo = (name: string, label: string, value?: boolean | null) => <Field label={label}><select name={name} defaultValue={value === true ? 'yes' : value === false ? 'no' : ''}><option value="">–</option><option value="yes">{t('yes')}</option><option value="no">{t('no')}</option></select></Field>;
  return (
    <FormDialog isWide title={t('exit.title')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('exit.main')}><select required value={main} onChange={(e) => setMain(e.target.value as ExitCause)}><option value="">{t('choose')}</option>{exitCauses.map((c) => <option key={c} value={c}>{t(`exit.cause.${c}`)}</option>)}</select></Field>
      <Field label={t('exit.next')}><input name="next" maxLength={200} defaultValue={a?.nextEmployer ?? ''} /></Field>
      <fieldset className="wide"><legend>{t('exit.others')}</legend><div className="picks">{exitCauses.filter((c) => c !== main).map((c) => <label key={c} className="check"><input type="checkbox" name="others" value={c} defaultChecked={a?.others.includes(c)} />{t(`exit.cause.${c}`)}</label>)}</div></fieldset>
      <p className="wide hint">{t('exit.rateNote')}</p>
      {exitTopics.map((k) => <Field key={k} label={t(`exit.topic.${k}`)}><select name={`rate.${k}`} defaultValue={a?.ratings[k] ?? ''}><option value="">–</option>{[1, 2, 3, 4, 5].map((v) => <option key={v} value={v}>{n(v)}</option>)}</select></Field>)}
      {yesNo('recommend', t('exit.recommend'), a?.wouldRecommend)}{yesNo('return', t('exit.return'), a?.wouldReturn)}
      {(['liked', 'toImprove', 'other'] as const).map((k) => <div key={k} className="wide"><Field label={t(`exit.${k}`)}><textarea name={k} rows={3} maxLength={2000} defaultValue={a?.[k] ?? ''} /></Field></div>)}
    </FormDialog>
  );
}

/** What the talks of a year say together. */
export function ExitsPage() {
  const { t, n, date } = useI18n();
  const [year, setYear] = useState(Number(today().slice(0, 4)));
  const summary = useApi<ExitSummary>(`/employees/exits?year=${year}`);
  const excel = useSend(() => download(`/employees/exits.xlsx?year=${year}`, `leavers-${year}.xlsx`));
  return (
    <>
      <Link to="/employees">{t('employees')}</Link>
      <Page title={t('exit.report')} note={t('exit.reportNote')} actions={<>
        <input className="year" type="number" aria-label={t('exit.year')} min={2000} max={2100} value={year} onChange={(e) => e.target.value.length === 4 && setYear(Number(e.target.value))} />
        <button disabled={excel.isPending} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>
      </>}>
        <ErrorNote error={excel.error} />
        <Loaded query={summary}>{(s) => s.left === 0 ? <Card><p className="empty">{t('exit.nobody')}</p></Card> : (
          <>
            <div className="kpis sums">
              <Card><span>{t('exit.left')}</span><strong>{n(s.left)}</strong></Card>
              <Card><span>{t('exit.held')}</span><strong>{n(s.held)}</strong><span>{t('share.of', { n: n(Math.round((100 * s.held) / s.left)) })}</span></Card>
              <Card><span>{t('exit.recommend')}</span><strong>{s.recommend === null ? '–' : `${n(s.recommend)}%`}</strong></Card>
              <Card><span>{t('exit.return')}</span><strong>{s.return === null ? '–' : `${n(s.return)}%`}</strong></Card>
            </div>
            <div className="columns charts">
              {s.causes.length > 0 && <Bars title={t('exit.main')} parts={s.causes.filter((c) => c.main > 0).map((c) => ({ name: t(`exit.cause.${c.cause}`), value: c.main }))} format={n} />}
              <Bars title={t('exit.onFile')} parts={s.onFile.map((r) => ({ name: r.name, value: r.count }))} format={n} />
              {s.held > 0 && <Bars title={t('exit.ratings')} note={t('exit.ratingsNote')} parts={s.ratings.map((r) => ({ name: t(`exit.topic.${r.topic}`), value: r.average }))} format={n} />}
            </div>
            <Card title={t('exit.byDepartment')}>
              <div className="scroll"><table>
                <thead><tr><th>{t('department')}</th><th className="num">{t('exit.left')}</th><th className="num">{t('exit.held')}</th><th>{t('exit.mostly')}</th></tr></thead>
                <tbody>{s.departments.map((d) => <tr key={d.department}><td>{d.department}</td><td className="num">{n(d.left)}</td><td className="num">{n(d.held)}</td><td>{d.main ? t(`exit.cause.${d.main}`) : <small>{t('exit.tooFew')}</small>}</td></tr>)}</tbody>
              </table></div>
            </Card>
            {s.missing.length > 0 && <Card title={t('exit.missing')}><ul className="requests">{s.missing.map((p) => <li key={p.id}><Link to={`/employees/${p.id}?tab=exit`}>{p.fullName}</Link><span>{t('until', { date: date(p.lastDay) })}</span></li>)}</ul></Card>}
          </>
        )}</Loaded>
      </Page>
    </>
  );
}
