import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import {
  api, useApi, type LineProblem, type PaidPersonRow, type PayMethod, type PayProfile, type PaySetup, type PersonPay, type SalaryChange, type SalaryWish, type TaxCategory,
} from '../api';
import { useI18n } from '../i18n';
import { MoreInputs, readMore, useMoreFacts } from '../more';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Pager, today, useDelayed, useMessage, useMoney, useSave, useSend } from '../ui';
import { Link } from 'react-router-dom';

const methods: PayMethod[] = ['Bank', 'MobileWallet', 'Cash'];
const categories: TaxCategory[] = ['General', 'WomanOrSenior', 'DisabledOrThirdGender', 'FreedomFighter', 'NonResident'];

/** Everybody with their salary, for payroll. */
export function SalaryList({ canEdit }: { canEdit: boolean }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(false);
  const typed = useDelayed(search);
  const people = useApi<{ total: number; pageSize: number; items: PaidPersonRow[] }>(`/payroll/people?page=${page}&search=${encodeURIComponent(typed)}`);
  return (
    <Card title={people.data && t('salariesOf', { n: people.data.total })} actions={canEdit && <button onClick={() => setLoading(true)}>{t('salaryList')}</button>}>
      <div className="filters"><input type="search" aria-label={t('search')} placeholder={t('search')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></div>
      <Loaded query={people}>{({ items, total, pageSize }) => (
        <>
          <div className="scroll">
            <table>
              <thead><tr><th>{t('employee')}</th><th>{t('position')}</th><th>{t('grade')}</th><th className="num">{t('gross')}</th><th>{t('since')}</th><th>{t('payMethod')}</th></tr></thead>
              <tbody>
                {items.map((p) => (
                  <tr key={p.id}>
                    <td><Link to={`/employees/${p.id}?tab=pay`}>{p.fullName}</Link><br /><small>{p.employeeNo}</small></td><td>{p.position}<br /><small>{p.department}</small></td><td>{p.grade}</td>
                    <td className="num">{p.gross === null ? <span className="status bad">{t('noSalary')}</span> : money(p.gross)}</td><td>{p.from && date(p.from)}</td>
                    <td>{p.method ? t(p.method) : <span className="status wait">{t('notEntered')}</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager total={total} size={pageSize} page={page} onChange={setPage} />
        </>
      )}</Loaded>
      {loading && <SalaryListDialog onClose={() => setLoading(false)} />}
      <p className="hint">{t('salariesNote')}</p>
    </Card>
  );
}

/** The tab on an employee's page. */
export function EmployeePay({ id }: { id: string }) {
  const { t } = useI18n();
  const person = useApi<PersonPay>(`/payroll/people/${id}`);
  const [asking, setAsking] = useState(false);
  return (
    <Loaded query={person}>{(p) => (
      <>
        {p.canEdit && <div className="actions end bar-above"><button className="primary" onClick={() => setAsking(true)}>{t(p.salaries.length > 0 ? 'changeSalary' : 'setSalary')}</button></div>}
        <Salaries person={p} />
        <Profile key={JSON.stringify(p.profile)} person={p} />
        {asking && <SalaryDialog person={{ id: p.id, name: p.fullName, grade: p.grade }} old={p.salaries[0]?.gross} start={p.salaries[0] && {
          employmentId: p.id, structureId: p.salaries[0].structureId, gross: p.salaries[0].gross, from: today(), extras: p.salaries[0].parts.filter((x) => x.isExtra),
        }} onClose={() => setAsking(false)} />}
      </>
    )}</Loaded>
  );
}

/** The salary of today with its parts, and the earlier ones. */
export function Salaries({ person }: { person: PersonPay }) {
  const { t, date } = useI18n();
  const money = useMoney();
  if (person.salaries.length === 0) return <Card title={t('salary')}><p className="empty">{t('noSalaryYet')}</p></Card>;
  const now = person.salaries.find((s) => s.from <= today()) ?? person.salaries[0];
  return (
    <div className="columns">
      <Card title={t('agreedSalary')}>
        <table>
          <tbody>
            {now.parts.map((p) => <tr key={p.componentId}><td>{p.name}{p.isExtra && <small> · {t('onTop')}</small>}</td><td className="num">{money(p.amount)}</td></tr>)}
            <tr><th>{t('gross')}</th><th className="num">{money(now.gross)}</th></tr>
          </tbody>
        </table>
        <p className="hint">{t('sinceDate', { date: date(now.from) })} · {now.structure}</p>
      </Card>
      <Card title={t('salaryHistory')}>
        <ul className="requests">{person.salaries.map((s) => <li key={s.id}><b>{money(s.gross)}</b><span>{t('fromDate', { date: date(s.from) })}</span></li>)}</ul>
      </Card>
    </div>
  );
}

function Profile({ person }: { person: PersonPay }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const more = useMoreFacts();
  const [editing, setEditing] = useState(false);
  const p = person.profile;
  return (
    <Card title={t('payProfile')} actions={person.canEdit && <button onClick={() => setEditing(true)}>{t('edit')}</button>}>
      {p === null ? <p className="empty">{t('noPayProfile')}</p> : (
        <Facts items={[
          [t('payMethod'), t(p.method)], [t('bankName'), [p.bankName, p.branch].filter(Boolean).join(', ')], [t('accountNo'), p.accountNo], [t('routingNo'), p.routingNo], [t('taxNo'), p.taxNo], ...more('profMore', p),
          [t('second.account'), p.second && `${p.second.bankName} ${p.second.accountNo}: ${p.second.percent !== null ? `${n(p.second.percent)}%` : money(p.second.amount!)}`],
          [t('taxCategory'), t(`tax.${p.taxCategory}`)], [t('disabledChild'), p.hasDisabledChild && t('yes')], [t('investment'), p.investment > 0 && money(p.investment)],
          [t('fund'), <>{t(p.inFund ? 'yes' : 'no')} · <Link to={`/payroll/fund/${person.id}`}>{t('fund.statement')}</Link></>], [t('overtime'), t(p.getsOvertime ? 'yes' : 'no')],
          [t('earlierIncome'), p.earlierYear !== null && `${p.earlierYear}–${p.earlierYear + 1}: ${money(p.earlierIncome)}, ${t('taxWord')} ${money(p.earlierTax)}`],
        ]} />
      )}
      {editing && <ProfileDialog id={person.id} start={p} onClose={() => setEditing(false)} />}
    </Card>
  );
}

function ProfileDialog({ id, start, onClose }: { id: string; start: PayProfile | null; onClose: () => void }) {
  const { t } = useI18n();
  const [method, setMethod] = useState<PayMethod>(start?.method ?? 'Bank');
  const [second, setSecond] = useState(!!start?.second);
  const [part, setPart] = useState<'percent' | 'amount'>(start?.second?.amount ? 'amount' : 'percent');
  const of = (form: FormData, key: string) => String(form.get(`second.${key}`) ?? '');
  const save = useSave((form) => api.put(`/payroll/people/${id}/profile`, {
    ...Object.fromEntries([...form].filter(([key]) => !key.startsWith('second.'))),
    second: method !== 'Bank' || !second ? null : { bankName: of(form, 'bankName'), branch: of(form, 'branch'), routingNo: of(form, 'routingNo'), accountNo: of(form, 'accountNo'), accountName: of(form, 'accountName'), [part]: Number(of(form, 'value')) },
    ...readMore('profMore', form), method, investment: Number(form.get('investment')), earlierYear: form.get('earlierYear') ? Number(form.get('earlierYear')) : null,
    earlierIncome: Number(form.get('earlierIncome')), earlierTax: Number(form.get('earlierTax')), hasDisabledChild: form.has('hasDisabledChild'), inFund: form.has('inFund'), getsOvertime: form.has('getsOvertime'),
  }), onClose);
  return (
    <FormDialog title={t('payProfile')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('payMethod')}><select value={method} onChange={(e) => setMethod(e.target.value as PayMethod)}>{methods.map((m) => <option key={m} value={m}>{t(m)}</option>)}</select></Field>
      {method === 'Cash' ? <span /> : <Field label={t(method === 'Bank' ? 'accountNo' : 'walletNo')}><input name="accountNo" required maxLength={200} defaultValue={start?.accountNo ?? ''} /></Field>}
      {method !== 'Cash' && <Field label={t(method === 'Bank' ? 'bankName' : 'walletName')}><input name="bankName" required={method === 'Bank'} maxLength={200} defaultValue={start?.bankName ?? ''} /></Field>}
      {method === 'Bank' && <Field label={t('branch')}><input name="branch" maxLength={200} defaultValue={start?.branch ?? ''} /></Field>}
      {method === 'Bank' && <Field label={t('routingNo')}><input name="routingNo" maxLength={200} defaultValue={start?.routingNo ?? ''} /></Field>}
      <MoreInputs form="profMore" start={start} without={method === 'Bank' ? [] : ['swiftCode']} />
      {method === 'Bank' && <Check name="hasSecond" on={second} onChange={setSecond}>{t('second.has')}</Check>}
      {method === 'Bank' && second && (
        <fieldset className="wide form">
          <legend>{t('second.account')}</legend>
          <Field label={t('bankName')}><input name="second.bankName" required maxLength={200} defaultValue={start?.second?.bankName} /></Field>
          <Field label={t('accountNo')}><input name="second.accountNo" required maxLength={200} defaultValue={start?.second?.accountNo} /></Field>
          <Field label={t('branch')}><input name="second.branch" maxLength={200} defaultValue={start?.second?.branch ?? ''} /></Field>
          <Field label={t('routingNo')}><input name="second.routingNo" maxLength={200} defaultValue={start?.second?.routingNo ?? ''} /></Field>
          <Field label={t('second.part')}><select value={part} onChange={(e) => setPart(e.target.value as 'percent')}><option value="percent">{t('second.percent')}</option><option value="amount">{t('second.amount')}</option></select></Field>
          <Field label={t(part === 'percent' ? 'share.percent' : 'amount')}><input name="second.value" type="number" required min={0.01} max={part === 'percent' ? 99.99 : undefined} step="0.01" defaultValue={start?.second?.[part] ?? ''} /></Field>
          <p className="wide hint">{t('second.note')}</p>
        </fieldset>
      )}
      <Field label={t('taxNo')}><input name="taxNo" maxLength={200} defaultValue={start?.taxNo ?? ''} /></Field>
      <Field label={t('taxCategory')}><select name="taxCategory" defaultValue={start?.taxCategory ?? 'General'}>{categories.map((c) => <option key={c} value={c}>{t(`tax.${c}`)}</option>)}</select></Field>
      <Field label={t('investment')}><input name="investment" type="number" min={0} step="0.01" defaultValue={start?.investment ?? 0} /></Field>
      <Check name="hasDisabledChild" on={start?.hasDisabledChild}>{t('disabledChild')}</Check>
      <Check name="inFund" on={start?.inFund}>{t('inFund')}</Check>
      <Check name="getsOvertime" on={start?.getsOvertime ?? true}>{t('getsOvertime')}</Check>
      <details className="wide" open={!!start?.earlierYear}>
        <summary>{t('earlierIncome')}</summary>
        <p className="hint">{t('earlierIncomeNote')}</p>
        <div className="form">
          <Field label={t('earlierYear')}><input name="earlierYear" type="number" min={2000} max={2100} defaultValue={start?.earlierYear ?? ''} /></Field>
          <Field label={t('taxableIncome')}><input name="earlierIncome" type="number" min={0} step="0.01" defaultValue={start?.earlierIncome ?? 0} /></Field>
          <Field label={t('taxTakenThere')}><input name="earlierTax" type="number" min={0} step="0.01" defaultValue={start?.earlierTax ?? 0} /></Field>
        </div>
      </details>
    </FormDialog>
  );
}

/** One new salary. While it is typed, its parts and the raise are shown. */
export function SalaryDialog({ person, start, old, reason, requestId, onClose }: {
  person: { id: string; name: string; grade?: string }; start?: SalaryWish; old?: number; reason?: string; requestId?: string; onClose: () => void;
}) {
  const { t } = useI18n();
  const message = useMessage();
  const setup = useApi<PaySetup>('/payroll/setup');
  const [form, setForm] = useState({
    structureId: start?.structureId ?? '', gross: start ? String(start.gross) : '', from: start?.from ?? today(),
    extras: (start?.extras ?? []).map((e) => ({ componentId: e.componentId, amount: String(e.amount) })),
  });
  const structures = setup.data?.structures.filter((s) => s.isActive || s.id === form.structureId) ?? [];
  const structureId = form.structureId || structures[0]?.id || '';
  const wish = { employmentId: person.id, structureId, gross: Number(form.gross), from: form.from, extras: form.extras.filter((e) => e.componentId && e.amount).map((e) => ({ ...e, amount: Number(e.amount) })) };
  const asked = useDelayed(JSON.stringify([wish]));
  const send = useSend((why: string) => requestId ? api.put(`/payroll/salaries/${requestId}`, { changes: [wish], reason: why }) : api.post('/payroll/salaries', { changes: [wish], reason: why }),
    () => { message(t('sent')); onClose(); });
  const check = useQuery({
    queryKey: ['salary-check', asked], enabled: !!structureId && wish.gross > 0 && !!wish.from && asked.includes(structureId) && !send.isPending, retry: false,
    queryFn: () => api.post<SalaryChange[]>('/payroll/salaries/check', JSON.parse(asked)),
  });
  const extras = setup.data?.components.filter((c) => c.use === 'None' && c.rules.kind === 'Earning' && c.rules.isActive) ?? [];
  const setExtra = (index: number, part: Partial<{ componentId: string; amount: string }>) => setForm({ ...form, extras: form.extras.map((e, i) => (i === index ? { ...e, ...part } : e)) });
  return (
    <FormDialog title={`${t(old === undefined ? 'setSalary' : 'changeSalary')}: ${person.name}`} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || !!check.error}
      onSubmit={(data) => send.mutate(String(data.get('reason')))}>
      <Field label={t('grossOfMonth')}><input type="number" min={1} step="0.01" required value={form.gross} onChange={(e) => setForm({ ...form, gross: e.target.value })} /></Field>
      <Field label={t('from')}><input type="date" required value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} /></Field>
      <Field label={t('structure')}>
        <select required value={structureId} onChange={(e) => setForm({ ...form, structureId: e.target.value })}>{structures.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select>
      </Field>
      <Field label={t('reason')}><input name="reason" required maxLength={200} defaultValue={reason} /></Field>
      <div className="wide">
        {form.extras.map((e, i) => (
          <div key={i} className="criterion">
            <select aria-label={t('component')} required value={e.componentId} onChange={(x) => setExtra(i, { componentId: x.target.value })}>
              <option value="">{t('choose')}</option>{extras.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </select>
            <input className="number" aria-label={t('amount')} type="number" min={0.01} step="0.01" required value={e.amount} onChange={(x) => setExtra(i, { amount: x.target.value })} />
            <button type="button" className="link" onClick={() => setForm({ ...form, extras: form.extras.filter((_, k) => k !== i) })}>{t('remove')}</button>
          </div>
        ))}
        {extras.length > 0 && <button type="button" className="link" onClick={() => setForm({ ...form, extras: [...form.extras, { componentId: '', amount: '' }] })}>{t('addExtra')}</button>}
      </div>
      <div className="wide"><ErrorNote error={check.error} />{check.data?.[0] && <SalaryOutcome change={check.data[0]} />}</div>
    </FormDialog>
  );
}

const raise = (c: SalaryChange) => (c.oldGross ? ((c.gross - c.oldGross) / c.oldGross) * 100 : null);

/** One salary with its parts, for the one who asks and the one who approves. */
export function SalaryOutcome({ change: c }: { change: SalaryChange }) {
  const { t, n, date, language } = useI18n();
  const money = useMoney();
  const more = raise(c);
  const total = c.parts.reduce((sum, p) => sum + p.amount, 0);
  return (
    <>
      <Facts items={[
        [t('newSalary'), <b>{money(c.gross)}</b>], [t('from'), date(c.from)], [t('salaryBefore'), c.oldGross !== null && money(c.oldGross)],
        [t('raise'), more !== null && `${more > 0 ? '+' : ''}${n(Math.round(more * 10) / 10)}%`], [t('structure'), c.structure], [t('grade'), c.grade],
      ]} />
      {(c.lowest !== null && c.gross < c.lowest || c.highest !== null && c.gross > c.highest) && <p className="notice">{t('outsideBand', { from: money(c.lowest!), to: money(c.highest!) })}</p>}
      <table className="compare">
        <tbody>
          {c.parts.map((p) => <tr key={p.componentId}><th>{(language === 'bn' && p.nameBn) || p.name}{p.isExtra && ` · ${t('onTop')}`}</th><td className="num">{money(p.amount)}</td></tr>)}
          {total !== c.gross && <tr><th>{t('eachMonth')}</th><td className="num"><b>{money(total)}</b></td></tr>}
        </tbody>
      </table>
    </>
  );
}

/** Many new salaries, for the approver. */
export function SalaryTable({ changes }: { changes: SalaryChange[] }) {
  const { t, n, date } = useI18n();
  const money = useMoney();
  const [sum, before] = [changes.reduce((x, c) => x + c.gross, 0), changes.reduce((x, c) => x + (c.oldGross ?? 0), 0)];
  return (
    <>
      <Facts items={[[t('peopleCount'), n(changes.length)], [t('together'), <b>{money(sum)}</b>], [t('salaryBefore'), money(before)]]} />
      <div className="scroll capped">
        <table>
          <thead><tr><th>{t('employee')}</th><th>{t('grade')}</th><th>{t('from')}</th><th className="num">{t('salaryBefore')}</th><th className="num">{t('newSalary')}</th><th className="num">{t('raise')}</th></tr></thead>
          <tbody>
            {changes.map((c) => {
              const outside = (c.lowest !== null && c.gross < c.lowest) || (c.highest !== null && c.gross > c.highest);
              return (
                <tr key={c.employmentId}>
                  <td>{c.name}<br /><small>{c.employeeNo} · {c.position}</small></td><td>{c.grade}</td><td>{date(c.from)}</td><td className="num">{c.oldGross === null ? '–' : money(c.oldGross)}</td>
                  <td className="num"><b>{money(c.gross)}</b>{outside && <><br /><span className="status wait">{t('offBand')}</span></>}</td>
                  <td className="num">{raise(c) === null ? '–' : `${n(Math.round(raise(c)! * 10) / 10)}%`}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </>
  );
}

/** Lines from a spreadsheet: read first, looked at, then sent as one request. */
export function SalaryListDialog({ start, requestId, onClose }: { start?: { changes: SalaryChange[]; reason: string }; requestId?: string; onClose: () => void }) {
  const setup = useApi<PaySetup>('/payroll/setup');
  const codeOf = (id: string) => setup.data?.structures.find((s) => s.id === id)?.code ?? '';
  return <Loaded query={setup}>{() => <ListForm text={start?.changes.map((c) => [c.employeeNo, codeOf(c.structureId), c.gross].join(',')).join('\n') ?? ''}
    from={start?.changes[0].from ?? today()} reason={start?.reason} codes={setup.data!.structures.filter((s) => s.isActive).map((s) => s.code)} requestId={requestId} onClose={onClose} />}</Loaded>;
}

function ListForm({ text: before, from, reason, codes, requestId, onClose }: { text: string; from: string; reason?: string; codes: string[]; requestId?: string; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const [text, setText] = useState(before);
  const read = useSend((body: object) => api.post<{ wishes: SalaryWish[]; problems: LineProblem[]; changes: SalaryChange[] }>('/payroll/salaries/read', body));
  const ready = read.data && read.data.problems.length === 0 ? read.data : undefined;
  const send = useSend((why: string) => requestId ? api.put(`/payroll/salaries/${requestId}`, { changes: ready!.wishes, reason: why }) : api.post('/payroll/salaries', { changes: ready!.wishes, reason: why }),
    () => { message(t('sent')); onClose(); });
  return (
    <FormDialog title={t('salaryList')} submit={t(ready ? 'submit' : 'readLines')} onClose={onClose} error={read.error ?? send.error} busy={read.isPending || send.isPending}
      onSubmit={(form) => ready ? send.mutate(String(form.get('reason'))) : read.mutate({ text, from: form.get('from'), reason: form.get('reason') })}>
      <p className="wide hint">{t('salaryListNote', { codes: codes.join(', ') })}</p>
      <div className="wide"><LinesField value={text} onChange={(value) => { setText(value); read.reset(); }} example={`E-1001,${codes[0]},45000`} /></div>
      <Field label={t('from')}><input name="from" type="date" required defaultValue={from} onChange={() => read.reset()} /></Field>
      <Field label={t('reason')}><input name="reason" required maxLength={200} defaultValue={reason} /></Field>
      <div className="wide">{read.data && <Problems list={read.data.problems} />}{ready && <SalaryTable changes={ready.changes} />}</div>
    </FormDialog>
  );
}

/** Takes pasted lines or a file with them. */
export function LinesField({ value, onChange, example }: { value: string; onChange: (value: string) => void; example: string }) {
  const { t } = useI18n();
  return (
    <>
      <Field label={t('pasteLines')}><textarea required value={value} placeholder={example} onChange={(e) => onChange(e.target.value)} /></Field>
      <Field label={t('orTextFile')}><input type="file" accept=".csv,.txt" onChange={(e) => e.target.files?.[0]?.text().then(onChange)} /></Field>
    </>
  );
}

export function Problems({ list }: { list: LineProblem[] }) {
  const { t } = useI18n();
  if (list.length === 0) return null;
  return (
    <>
      <p className="error">{t('linesWrong')}</p>
      <ul className="requests">{list.map((p) => <li key={p.line}><b>{t('row', { n: p.line })}</b><span>{p.text}</span><span className="status bad">{t(`line.${p.code}`)}</span></li>)}</ul>
    </>
  );
}
