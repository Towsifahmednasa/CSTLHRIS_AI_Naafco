import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  api, download, useApi, type IssueCode, type JournalLine, type LineProblem, type Me, type PayComponent, type PayInput, type PayrollOverview, type PaySetup, type Run, type RunResult, type RunRow, type RunState, type RunPayload,
} from '../api';
import { MonthChart } from '../chart';
import { useI18n } from '../i18n';
import {
  addDays, Card, ErrorNote, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useMoney, useSave, useSend, type Choice,
} from '../ui';
import { useCompact } from './Analytics';
import { Extras } from './Extras';
import { Fund } from './Fund';
import { Settlements } from './Settlements';
import { LinesField, Problems, SalaryList } from './Salary';

const tabs = ['overview', 'runs', 'salaries', 'entries', 'extras', 'fund', 'settlements'] as const;
const lastMonth = () => addDays(today().slice(0, 8) + '01', -1).slice(0, 7);

export function Payroll({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'overview';
  const canEdit = me.roles.includes('Payroll');
  return (
    <Page title={t('payroll')} note={t('payrollNote')}>
      <Tabs names={tabs.map((x) => [x, t(`payroll.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'overview' ? <Overview canEdit={canEdit} /> : tab === 'runs' ? <Runs canEdit={canEdit} /> : tab === 'salaries' ? <SalaryList canEdit={canEdit} /> : tab === 'entries' ? <Entries canEdit={canEdit} /> : tab === 'extras' ? <Extras canEdit={canEdit} /> : tab === 'fund' ? <Fund canEdit={canEdit} /> : <Settlements />}
    </Page>
  );
}

const stages: RunState[] = ['Draft', 'Submitted', 'Approved', 'Paid'];

/** Where the newest payroll stands, what is wrong in it, and how the months went. */
function Overview({ canEdit }: { canEdit: boolean }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const compact = useCompact();
  const overview = useApi<PayrollOverview>('/payroll/overview');
  const more = (now: number, before: number | null) => before ? `${now >= before ? '+' : '−'}${n(Math.abs(Math.round((1000 * (now - before)) / before) / 10))}%` : '–';
  return (
    <Loaded query={overview}>{({ months, last }) => !last ? <Card><p className="empty">{t('noRuns')}</p>{canEdit && <Link className="button primary" to="/payroll?tab=runs">{t('startRun')}</Link>}</Card> : (
      <>
        <Card title={t('payroll.of', { month: month(last.month) })} actions={<Link className="button" to={`/payroll/${last.id}`}>{t('payroll.open')}</Link>}>
          <ol className="stages">{stages.map((s, i) => <li key={s} className={i < stages.indexOf(last.state) || last.state === 'Paid' ? 'done' : s === last.state ? 'now' : undefined} aria-current={s === last.state ? 'step' : undefined}>{t(s as 'Paid')}</li>)}</ol>
        </Card>
        <RunSums {...last.totals} peopleBefore={last.before?.totals.people ?? null} netBefore={last.before?.totals.net ?? null} />
        <div className="columns">
          <Card title={t('payroll.toCheck')}>
            <ul className="requests">
              {!last.hasAttendance && <li><Link to="/attendance?tab=month">{t('payroll.noAttendance')}</Link><span className="status wait">!</span></li>}
              {last.leftOut > 0 && <li><Link to={`/payroll/${last.id}`}>{t('payroll.leftOut')}</Link><span className="status wait">{n(last.leftOut)}</span></li>}
              {last.issues.map((i) => <li key={i.code}><Link to={`/payroll/${last.id}?issue=${i.code}`}>{t(`issue.${i.code}`)}</Link><span className={`status ${i.isError ? 'bad' : 'wait'}`}>{n(i.count)}</span></li>)}
            </ul>
            {last.hasAttendance && last.leftOut + last.issues.length === 0 && <p className="empty">{t('payroll.nothingWrong')}</p>}
          </Card>
          <Card title={t('payroll.changed')}>
            {!last.before ? <p className="empty">{t('firstRun')}</p> : <Movers list={last.components.map((c) => ({ name: c.name, by: c.amount - (c.before ?? 0) }))} />}
          </Card>
        </div>
        <div className="columns charts">
          <MonthChart title={t('net')} months={months.map((m) => m.month)} series={[{ name: t('net'), values: months.map((m) => m.totals.net) }]} format={(v) => money(v)} short={compact} />
          <MonthChart title={t('peopleCount')} kind="line" months={months.map((m) => m.month)} series={[{ name: t('peopleCount'), values: months.map((m) => m.totals.people) }]} format={(v) => n(v)} />
        </div>
        <Card title={t('payroll.byDepartment')}>
          <div className="scroll"><table>
            <thead><tr><th>{t('department')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('ana.cost')}</th><th className="num">{t('monthBefore')}</th><th className="num">{t('difference')}</th></tr></thead>
            <tbody>{last.departments.map((d) => <tr key={d.department}><td>{d.department}</td><td className="num">{n(d.people)}</td><td className="num">{money(d.cost)}</td><td className="num">{d.before === null ? '–' : money(d.before)}</td><td className="num">{more(d.cost, d.before)}</td></tr>)}</tbody>
          </table></div>
        </Card>
      </>
    )}</Loaded>
  );
}

/** What moved the sum most since the month before. */
function Movers({ list }: { list: { name: string; by: number }[] }) {
  const { t } = useI18n();
  const money = useMoney();
  const moved = list.filter((x) => x.by !== 0).sort((a, b) => Math.abs(b.by) - Math.abs(a.by)).slice(0, 6);
  return moved.length === 0 ? <p className="empty">{t('payroll.noChange')}</p> : <ul className="requests">{moved.map((x) => <li key={x.name}><span>{x.name}</span><b>{x.by > 0 ? '+' : '−'}{money(Math.abs(x.by))}</b></li>)}</ul>;
}

function Runs({ canEdit }: { canEdit: boolean }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const navigate = useNavigate();
  const runs = useApi<RunRow[]>('/payroll/runs');
  const [starting, setStarting] = useState(false);
  const start = useSend((of: string) => api.post<{ id: string }>('/payroll/runs', { month: `${of}-01` }), ({ id }) => navigate(`/payroll/${id}`));
  return (
    <Card title={t('payroll.runs')} actions={canEdit && <button className="primary" onClick={() => setStarting(true)}>{t('startRun')}</button>}>
      <Loaded query={runs}>{(list) => list.length === 0 ? <p className="empty">{t('noRuns')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('month')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('gross')}</th><th className="num">{t('deductions')}</th><th className="num">{t('net')}</th><th>{t('state')}</th></tr></thead>
            <tbody>
              {list.map((r) => (
                <tr key={r.id}><td><Link to={`/payroll/${r.id}`}>{month(r.month)}</Link></td><td className="num">{n(r.totals.people)}</td><td className="num">{money(r.totals.gross)}</td>
                  <td className="num">{money(r.totals.deductions)}</td><td className="num"><b>{money(r.totals.net)}</b></td><td><Status value={r.state} /></td></tr>
              ))}
            </tbody>
          </table>
        </div>
      )}</Loaded>
      {starting && (
        <FormDialog title={t('startRun')} submit={t('calculate')} onClose={() => setStarting(false)} error={start.error} busy={start.isPending} onSubmit={(form) => start.mutate(String(form.get('month')))}>
          <Field label={t('month')}><input name="month" type="month" required max={today().slice(0, 7)} defaultValue={lastMonth()} /></Field>
          <p className="wide hint">{t('startRunNote')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

type Step = 'submit' | 'pay' | 'reverse' | 'discard';

export function RunPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, date, month, time } = useI18n();
  const message = useMessage();
  const navigate = useNavigate();
  const run = useApi<Run>(`/payroll/runs/${id}`);
  const [step, setStep] = useState<Step>();
  const canEdit = me.roles.includes('Payroll');
  const calculate = useSend(() => api.post(`/payroll/runs/${id}/calculate`, {}), () => message(t('calculated')));
  const send = useSend((form: FormData) => step === 'discard' ? api.remove(`/payroll/runs/${id}`)
    : api.post(`/payroll/runs/${id}/${step}`, step === 'pay' ? { paidOn: form.get('paidOn') } : step === 'reverse' ? { reason: form.get('reason') } : {}), () => {
    message(t(step === 'submit' || step === 'reverse' ? 'sent' : 'saved'));
    setStep(undefined);
    if (step === 'discard') navigate('/payroll');
  });
  return (
    <>
      <Link to="/payroll">{t('payroll')}</Link>
      <Loaded query={run}>{(r) => {
        const of = r.month.slice(0, 7);
        const file = (path: string, name: string) => () => download(`/payroll/runs/${id}/${path}`, `${name}-${of}`);
        const isApproved = r.state === 'Approved' || r.state === 'Paid';
        return (
          <Page title={`${t('payroll')}: ${month(r.month)}`}
            note={<><Status value={r.state} /> {t('calculatedAt', { time: time(r.calculatedAt) })}{r.paidOn && ` · ${t('paidOn')}: ${date(r.paidOn)}`}</>}
            actions={<>
              {r.requestId && <Link className="button" to={`/approvals/${r.requestId}`}>{t('seeApproval')}</Link>}
              {r.reversalId && <Link className="button" to={`/approvals/${r.reversalId}`}>{t('payroll.reversal')}</Link>}
              {canEdit && r.isOpen && <>
                <button className="danger" onClick={() => setStep('discard')}>{t('remove')}</button>
                <button disabled={calculate.isPending} onClick={() => calculate.mutate(undefined)}>{t(calculate.isPending ? 'calculating' : 'calculateAgain')}</button>
                <button className="primary" disabled={r.totals.errors > 0} onClick={() => setStep('submit')}>{t('submit')}</button>
              </>}
              {canEdit && isApproved && <button className="danger" onClick={() => setStep('reverse')}>{t('reverse')}</button>}
              {canEdit && r.state === 'Approved' && <button className="primary" onClick={() => setStep('pay')}>{t('markPaid')}</button>}
            </>}>
            <ErrorNote error={calculate.error} />
            {!r.hasAttendance && <p className="notice">{t('noAttendance')} <Link to="/attendance?tab=month">{t('closeMonth')}</Link></p>}
            {r.leftOut.length > 0 && <p className="notice">{t('leftOut', { n: r.leftOut.length })} {r.leftOut.slice(0, 10).map((l, i) => <span key={l.employmentId}>{i > 0 && ', '}<Link to={`/employees/${l.employmentId}?tab=pay`}>{l.name}</Link></span>)}{r.leftOut.length > 10 && ' …'}</p>}
            <RunSums {...r.totals} peopleBefore={r.before?.totals.people ?? null} netBefore={r.before?.totals.net ?? null} />
            <Card title={t('files')}>
              <div className="actions">
                <button onClick={file('register.xlsx', 'payroll')}>{t('register')}</button>
                {isApproved && <>
                  <button onClick={file('bank?method=Bank', 'bank')}>{t('bankFile')}</button><button onClick={file('bank?method=MobileWallet', 'wallet')}>{t('walletFile')}</button>
                  <button onClick={file('bank?method=Cash', 'cash')}>{t('cashFile')}</button><button onClick={file('tax.xlsx', 'tax')}>{t('taxFile')}</button><button onClick={file('journal.xlsx', 'journal')}>{t('journalFile')}</button>
                </>}
              </div>
              {!isApproved && <p className="hint">{t('filesLater')}</p>}
            </Card>
            <Results run={r} />
            <Card title={t('byComponent')}><Components list={r.components} /></Card>
            {isApproved && <Journal id={r.id} />}
            {step && (
              <FormDialog title={t(`run.${step}`)} submit={t(`run.${step}`)} onClose={() => setStep(undefined)} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
                <p className="wide">{t(`run.${step}Note`, { month: month(r.month) })}</p>
                {step === 'pay' && <Field label={t('paidOn')}><input name="paidOn" type="date" required max={today()} defaultValue={today()} /></Field>}
                {step === 'reverse' && <div className="wide"><Field label={t('reason')}><input name="reason" required maxLength={200} /></Field></div>}
              </FormDialog>
            )}
          </Page>
        );
      }}</Loaded>
    </>
  );
}

export function RunSums({ people, gross, deductions, net, employerCost, peopleBefore, netBefore }: Pick<RunPayload, 'people' | 'gross' | 'deductions' | 'net' | 'employerCost' | 'peopleBefore' | 'netBefore'>) {
  const { t, n } = useI18n();
  const money = useMoney();
  const more = netBefore ? ((net - netBefore) / netBefore) * 100 : null;
  return (
    <div className="kpis sums">
      <Card><span>{t('net')}</span><strong>{money(net)}</strong><span>{more !== null ? t('comparedBefore', { n: `${more > 0 ? '+' : ''}${n(Math.round(more * 10) / 10)}%` }) : t('firstRun')}</span></Card>
      <Card><span>{t('gross')}</span><strong>{money(gross)}</strong></Card>
      <Card><span>{t('deductions')}</span><strong>{money(deductions)}</strong></Card>
      <Card><span>{t('employerPays')}</span><strong>{money(employerCost)}</strong></Card>
      <Card><span>{t('peopleCount')}</span><strong>{n(people)}</strong>{peopleBefore !== null && <span>{t('beforeN', { n: peopleBefore })}</span>}</Card>
    </div>
  );
}

export function Components({ list }: { list: RunPayload['components'] | Run['components'] }) {
  const { t, language } = useI18n();
  const money = useMoney();
  return (
    <div className="scroll">
      <table>
        <thead><tr><th>{t('component')}</th><th>{t('kind')}</th><th className="num">{t('monthBefore')}</th><th className="num">{t('thisMonth')}</th><th className="num">{t('difference')}</th></tr></thead>
        <tbody>
          {list.map((c) => (
            <tr key={c.name}>
              <td>{(language === 'bn' && 'nameBn' in c && c.nameBn) || c.name}</td><td>{t(`kind.${c.kind}`)}</td><td className="num">{c.before === null ? '–' : money(c.before)}</td><td className="num">{money(c.amount)}</td>
              <td className="num">{c.before === null ? '–' : money(c.amount - c.before)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function Results({ run }: { run: Run }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const [search, setSearch] = useState('');
  const [issue, setIssue] = useState<IssueCode | ''>(() => { const asked = new URLSearchParams(location.search).get('issue'); return run.issues.find((i) => i.code === asked)?.code ?? ''; });
  const [page, setPage] = useState(1);
  const typed = useDelayed(search);
  const rows = useApi<{ total: number; pageSize: number; items: RunResult[] }>(`/payroll/runs/${run.id}/results?page=${page}&search=${encodeURIComponent(typed)}${issue && `&issue=${issue}`}`);
  return (
    <Card title={t('results')}>
      <div className="filters">
        <input type="search" aria-label={t('search')} placeholder={t('search')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
        <Field label={t('toCheck')}>
          <select value={issue} onChange={(e) => { setIssue(e.target.value as IssueCode | ''); setPage(1); }}>
            <option value="">{t('allEmployed')}</option>{run.issues.map((i) => <option key={i.code} value={i.code}>{t(`issue.${i.code}`)} ({n(i.count)})</option>)}
          </select>
        </Field>
      </div>
      <Loaded query={rows}>{({ items, total, pageSize }) => items.length === 0 ? <p className="empty">{t('nobodyFound')}</p> : (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('employee')}</th><th className="num">{t('gross')}</th><th className="num">{t('deductions')}</th><th className="num">{t('net')}</th><th className="num">{t('monthBefore')}</th><th>{t('toCheck')}</th></tr></thead>
              <tbody>
                {items.map((r) => (
                  <tr key={r.id}>
                    <td><Link to={`/pay/${r.id}`}>{r.name}</Link><br /><small>{r.employeeNo} · {r.department}</small></td><td className="num">{money(r.gross)}</td><td className="num">{money(r.deductions)}</td>
                    <td className="num"><b>{money(r.net)}</b></td><td className="num">{r.netBefore === null ? '–' : money(r.netBefore)}</td>
                    <td className="chips">{r.issues.map((i) => <span key={i.code} className={`status ${i.isError ? 'bad' : 'wait'}`}>{t(`issue.${i.code}`)}{i.detail && `: ${i.detail}${i.code === 'BigChange' ? '%' : ''}`}</span>)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager total={total} size={pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
    </Card>
  );
}

function Journal({ id }: { id: string }) {
  const { t } = useI18n();
  const money = useMoney();
  const journal = useApi<JournalLine[]>(`/payroll/runs/${id}/journal`);
  const sum = (key: 'debit' | 'credit') => money(journal.data?.reduce((x, l) => x + (l[key] ?? 0), 0) ?? 0);
  return (
    <Card title={t('journalFile')}>
      <Loaded query={journal}>{(list) => (
        <div className="scroll capped">
          <table>
            <thead><tr><th>{t('glAccount')}</th><th>{t('text')}</th><th>{t('department')}</th><th className="num">{t('debit')}</th><th className="num">{t('credit')}</th></tr></thead>
            <tbody>
              {list.map((l, i) => <tr key={i}><td>{l.account ?? <span className="status wait">{t('none')}</span>}</td><td>{l.text}</td><td>{l.department}</td><td className="num">{l.debit !== null && money(l.debit)}</td><td className="num">{l.credit !== null && money(l.credit)}</td></tr>)}
              <tr><th colSpan={3}>{t('total')}</th><th className="num">{sum('debit')}</th><th className="num">{sum('credit')}</th></tr>
            </tbody>
          </table>
        </div>
      )}</Loaded>
    </Card>
  );
}

/** What belongs to one month only: a bonus, a fine, a correction. */
function Entries({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const money = useMoney();
  const [month, setMonth] = useState(today().slice(0, 7));
  const [open, setOpen] = useState<'one' | 'list' | 'bonus'>();
  const setup = useApi<PaySetup>('/payroll/setup');
  const rows = useApi<PayInput[]>(`/payroll/inputs?month=${month}-01`);
  const message = useMessage();
  const remove = useSend((id: string) => api.remove(`/payroll/inputs/${id}`), () => message(t('removed')));
  const takeBack = useSend((componentId: string) => api.remove(`/payroll/inputs/bonus?month=${month}-01&componentId=${componentId}`), () => message(t('removed')));
  const components = setup.data?.components.filter((c) => c.use === 'None' && c.rules.kind !== 'EmployerCost' && c.rules.isActive) ?? [];
  const bonuses = [...new Set(rows.data?.filter((r) => r.origin === 'Bonus').map((r) => r.component))];
  return (
    <Card title={t('payroll.entries')} actions={<>
      <input className="year" type="month" aria-label={t('month')} required value={month} onChange={(e) => e.target.value && setMonth(e.target.value)} />
      {canEdit && <><button onClick={() => setOpen('bonus')}>{t('giveBonus')}</button><button onClick={() => setOpen('list')}>{t('entryList')}</button><button className="primary" onClick={() => setOpen('one')}>{t('addEntry')}</button></>}
    </>}>
      <p className="hint">{t('entriesNote')}</p>
      <ErrorNote error={remove.error ?? takeBack.error} />
      {canEdit && bonuses.map((name) => {
        const id = components.find((c) => c.name === name)?.id;
        return id && <p key={name} className="notice">{t('bonusGiven', { name })} <button className="link" disabled={takeBack.isPending} onClick={() => takeBack.mutate(id)}>{t('takeBackAll')}</button></p>;
      })}
      <Loaded query={rows}>{(list) => list.length === 0 ? <p className="empty">{t('noEntries')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr><th>{t('employee')}</th><th>{t('component')}</th><th className="num">{t('amount')}</th><th>{t('note')}</th><th>{t('enteredBy')}</th><th /></tr></thead>
            <tbody>
              {list.slice(0, 500).map((r) => (
                <tr key={r.id}><td>{r.name}</td><td>{r.component}</td><td className="num">{r.kind === 'Deduction' && '−'}{money(r.amount)}</td><td>{r.note}</td><td>{r.byName}<br /><small>{t(`origin.${r.origin}`)}</small></td>
                  <td className="row-actions">{canEdit && r.origin !== 'Extra' && <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>{t('remove')}</button>}</td></tr>
              ))}
            </tbody>
          </table>
          {list.length > 500 && <p className="hint">{t('firstShown', { n: 500, of: list.length })}</p>}
        </div>
      )}</Loaded>
      {open === 'one' && <EntryDialog month={month} components={components} onClose={() => setOpen(undefined)} />}
      {open === 'list' && <EntryListDialog month={month} components={components} onClose={() => setOpen(undefined)} />}
      {open === 'bonus' && <BonusDialog month={month} components={components.filter((c) => c.rules.kind === 'Earning')} onClose={() => setOpen(undefined)} />}
    </Card>
  );
}

type EntryProps = { month: string; components: PayComponent[]; onClose: () => void };
const ComponentField = ({ components }: { components: PayComponent[] }) => {
  const { t } = useI18n();
  return <Field label={t('component')}><select name="componentId" required defaultValue=""><option value="">{t('choose')}</option>{components.map((c) => <option key={c.id} value={c.id}>{c.name}{c.rules.kind === 'Deduction' && ` (${t('kind.Deduction')})`}</option>)}</select></Field>;
};

function EntryDialog({ month, components, onClose }: EntryProps) {
  const { t } = useI18n();
  const [person, setPerson] = useState<Choice | null>(null);
  const save = useSave((form) => api.post('/payroll/inputs', { ...Object.fromEntries(form), employmentId: person!.id, month: `${month}-01`, amount: Number(form.get('amount')) }), onClose);
  return (
    <FormDialog title={t('addEntry')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !person} onSubmit={(form) => save.mutate(form)}>
      <PersonPicker label={t('employee')} own value={person} onChange={setPerson} />
      <ComponentField components={components} />
      <Field label={t('amount')}><input name="amount" type="number" step="0.01" required /></Field>
      <Field label={t('note')}><input name="note" maxLength={200} /></Field>
      <p className="wide hint">{t('entryNote')}</p>
    </FormDialog>
  );
}

function EntryListDialog({ month, components, onClose }: EntryProps) {
  const { t } = useI18n();
  const message = useMessage();
  const [text, setText] = useState('');
  const send = useSend((note: string) => api.post<{ added: number; problems: LineProblem[] }>('/payroll/inputs/import', { text, month: `${month}-01`, note }), (r) => {
    if (r.problems.length > 0) return;
    message(t('linesAdded', { n: r.added }));
    onClose();
  });
  return (
    <FormDialog title={t('entryList')} submit={t('save')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(String(form.get('note')))}>
      <p className="wide hint">{t('entryListNote', { codes: components.map((c) => c.code).join(', ') })}</p>
      <div className="wide"><LinesField value={text} onChange={(value) => { setText(value); send.reset(); }} example={`E-1001,${components[0]?.code},2500`} /></div>
      <Field label={t('note')}><input name="note" maxLength={200} /></Field>
      <div className="wide">{send.data && <Problems list={send.data.problems} />}</div>
    </FormDialog>
  );
}

function BonusDialog({ month, components, onClose }: EntryProps) {
  const { t } = useI18n();
  const money = useMoney();
  const message = useMessage();
  const send = useSend((form: FormData) => api.post<{ added: number; total: number }>('/payroll/inputs/bonus', {
    month: `${month}-01`, componentId: form.get('componentId'), percentOfBasic: Number(form.get('percentOfBasic')), minServiceMonths: Number(form.get('minServiceMonths')), note: form.get('note'),
  }), (r) => { message(t('bonusDone', { n: r.added, total: money(r.total) })); onClose(); });
  return (
    <FormDialog title={t('giveBonus')} submit={t('giveBonus')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <p className="wide hint">{t('bonusNote')}</p>
      <ComponentField components={components} />
      <Field label={t('percentOfBasic')}><input name="percentOfBasic" type="number" min={1} max={1000} step="0.01" required defaultValue={100} /></Field>
      <Field label={t('minServiceMonths')}><input name="minServiceMonths" type="number" min={0} max={240} required defaultValue={12} /></Field>
      <Field label={t('note')}><input name="note" maxLength={200} /></Field>
    </FormDialog>
  );
}
