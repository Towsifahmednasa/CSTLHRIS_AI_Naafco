import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type LoanDetail, type LoanProduct, type LoanRow, type Me } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, Status, Tabs, today, useDelayed, useMessage, useMoney, useSave, useSend, type Choice } from '../ui';

const nextMonth = () => addDays(today().slice(0, 8) + '28', 7).slice(0, 7);

export function Loans({ me }: { me: Me }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const [params, setParams] = useSearchParams();
  const sees = me.roles.some((r) => r === 'Payroll' || r === 'HrHead');
  const names = [...(me.employmentId ? [['mine', t('myLoans')]] : []), ...(sees ? [['all', t('allLoans')]] : [])] as ['mine' | 'all', string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? names[0][0];
  const loans = useApi<LoanRow[]>(`/loans?all=${tab === 'all'}`);
  const [asking, setAsking] = useState(false);
  const [open, setOpen] = useState<string>();
  const canEdit = me.roles.includes('Payroll');
  return (
    <Page title={t('loans')} note={t('loansNote')} actions={<>
      {tab === 'all' && <button onClick={() => download('/loans/balances.xlsx', 'loans.xlsx')}>{t('loanFile')}</button>}
      {(tab === 'mine' || canEdit) && <button className="primary" onClick={() => setAsking(true)}>{t('askLoan')}</button>}
    </>}>
      {names.length > 1 && <Tabs names={names} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />}
      <Card>
        <Loaded query={loans}>{(list) => list.length === 0 ? <p className="empty">{t('noLoans')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr>{tab === 'all' && <th>{t('employee')}</th>}<th>{t('loanKind')}</th><th className="num">{t('amount')}</th><th className="num">{t('installment')}</th><th>{t('firstMonth')}</th><th className="num">{t('stillOwed')}</th><th>{t('state')}</th></tr></thead>
              <tbody>
                {list.map((l) => (
                  <tr key={l.id}>
                    {tab === 'all' && <td>{l.employee}</td>}<td><button className="link" onClick={() => setOpen(l.id)}>{l.product}</button></td><td className="num">{money(l.amount)}</td>
                    <td className="num">{money(l.installment)}<br /><small>{t('timesN', { n: n(l.installments) })}</small></td><td>{month(l.firstMonth)}</td><td className="num"><b>{l.balance > 0 ? money(l.balance) : '–'}</b></td><td><Status value={l.status} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}</Loaded>
      </Card>
      {asking && <LoanDialog forOthers={tab === 'all'} onClose={() => setAsking(false)} />}
      {open && <LoanWindow id={open} canEdit={canEdit} me={me} onClose={() => setOpen(undefined)} />}
    </Page>
  );
}

type LoanStart = { productId: string; amount: number; installments: number; firstMonth: string; reason: string; guarantor?: string | null; guarantorId?: string | null };

/** Asks for a loan. With one that was sent back it sends that one again. */
export function LoanDialog({ start, loanId, forOthers = false, onClose }: { start?: LoanStart; loanId?: string; forOthers?: boolean; onClose: () => void }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const message = useMessage();
  const products = useApi<LoanProduct[]>('/loans/products');
  const [person, setPerson] = useState<Choice | null>(null);
  const [form, setForm] = useState({
    productId: start?.productId ?? '', amount: start ? String(start.amount) : '', installments: start ? String(start.installments) : '1', firstMonth: start?.firstMonth.slice(0, 7) ?? nextMonth(), reason: start?.reason ?? '',
  });
  const [guarantor, setGuarantor] = useState<Choice | null>(start?.guarantorId ? { id: start.guarantorId, name: start.guarantor ?? '' } : null);
  const set = (part: Partial<typeof form>) => setForm({ ...form, ...part });
  const rules = products.data?.find((p) => p.id === form.productId)?.rules;
  const body = { ...form, amount: Number(form.amount), installments: Number(form.installments), firstMonth: `${form.firstMonth}-01`, employmentId: person?.id ?? null, guarantorId: guarantor?.id ?? null };
  const asked = useDelayed(JSON.stringify({ ...body, reason: 'x' }));
  const send = useSend(() => loanId ? api.put(`/loans/${loanId}`, body) : api.post('/loans', body), () => { message(t('sent')); onClose(); });
  const check = useQuery({
    queryKey: ['loan-check', asked, loanId], enabled: !!form.productId && body.amount > 0 && body.installments > 0 && !!form.firstMonth && asked.includes(form.productId) && (!forOthers || !!person) && !send.isPending, retry: false,
    queryFn: () => api.post<{ interest: number; installment: number; lastInstallment: number; lastMonth: string; otherLoans: number }>(`/loans/check${loanId ? `?except=${loanId}` : ''}`, JSON.parse(asked)),
  });
  return (
    <FormDialog title={t('askLoan')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || !!check.error || (forOthers && !person)} onSubmit={() => send.mutate(undefined)}>
      {forOthers && <div className="wide"><PersonPicker label={t('employee')} own value={person} onChange={setPerson} /></div>}
      <Field label={t('loanKind')}>
        <select required value={form.productId} onChange={(e) => set({ productId: e.target.value })}><option value="">{t('choose')}</option>{products.data?.filter((p) => p.rules.isActive).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select>
      </Field>
      <Field label={t('amount')}><input type="number" min={1} step="0.01" required value={form.amount} onChange={(e) => set({ amount: e.target.value })} /></Field>
      <Field label={t('installments')}><input type="number" min={1} max={rules?.maxInstallments ?? 120} required value={form.installments} onChange={(e) => set({ installments: e.target.value })} /></Field>
      <Field label={t('firstMonth')}><input type="month" required min={today().slice(0, 7)} value={form.firstMonth} onChange={(e) => set({ firstMonth: e.target.value })} /></Field>
      <PersonPicker label={t('loanGuarantor')} value={guarantor} onChange={setGuarantor} />
      <div className="wide"><Field label={t('whatFor')}><input required maxLength={1000} value={form.reason} onChange={(e) => set({ reason: e.target.value })} /></Field></div>
      {rules && <p className="wide hint">{[
        rules.maxTimesGross > 0 && t('atMostTimes', { n: n(rules.maxTimesGross) }), rules.maxAmount !== null && t('atMostAmount', { amount: money(rules.maxAmount) }), t('atMostMonths', { n: rules.maxInstallments }),
        rules.minServiceMonths > 0 && t('afterMonthsOf', { n: rules.minServiceMonths }), rules.interestPercent > 0 && t('interestOf', { n: n(rules.interestPercent) }),
      ].filter(Boolean).join(' · ')}</p>}
      <div className="wide">
        <ErrorNote error={check.error} />
        {check.data && <p className="notice">{t('loanComesTo', { amount: money(check.data.installment), month: month(check.data.lastMonth), last: money(check.data.lastInstallment) })}
          {check.data.interest > 0 && ` ${t('withInterest', { amount: money(check.data.interest) })}`}{check.data.otherLoans > 0 && ` ${t('otherLoans', { amount: money(check.data.otherLoans) })}`}</p>}
      </div>
    </FormDialog>
  );
}

/** One loan: the account, what is still to come, and what payroll can do with it. */
function LoanWindow({ id, canEdit, me, onClose }: { id: string; canEdit: boolean; me: Me; onClose: () => void }) {
  const { t, date, month } = useI18n();
  const money = useMoney();
  const loan = useApi<LoanDetail>(`/loans/${id}`);
  const [what, setWhat] = useState<'pay-out' | 'repayments' | 'plan' | 'cancel'>();
  const save = useSave((form) => what === 'plan' ? api.put(`/loans/${id}/plan`, { installment: Number(form.get('installment')), nextMonth: `${form.get('nextMonth')}-01` })
    : api.post(`/loans/${id}/${what}`, what === 'repayments' ? { ...Object.fromEntries(form), amount: Number(form.get('amount')) } : what === 'pay-out' ? { on: form.get('on') } : {}), () => setWhat(undefined));
  const [on, setOn] = useState(today());
  const [amount, setAmount] = useState('');
  const l = loan.data?.loan;
  const early = useApi<{ balance: number; interestBack: number; amount: number }>(`/loans/${id}/early?on=${on}`, l?.status === 'Running' && !!on);
  const can = canEdit && l && l.employmentId !== me.employmentId;
  return (
    <FormDialog title={l ? `${l.product}${l.employee ? `: ${l.employee}` : ''}` : t('loans')} submit={what && t(`loan.${what}`)} onClose={() => (what ? setWhat(undefined) : onClose())} error={save.error} busy={save.isPending}
      onSubmit={(form) => what && save.mutate(form)}>
      <Loaded query={loan}>{({ loan: x, reason, guarantor, entries, plan }) => (
        <>
          {!what && <div className="wide">
            <Facts items={[
              [t('state'), <Status value={x.status} />], [t('amount'), money(x.amount)], [t('interest'), x.interest > 0 && money(x.interest)], [t('installment'), money(x.installment)], [t('stillOwed'), <b>{money(x.balance)}</b>], [t('freeToday'), !!early.data?.interestBack && t('freeTodayFor', { amount: money(early.data.amount), back: money(early.data.interestBack) })], [t('whatFor'), reason], [t('loanGuarantor'), guarantor],
            ]} />
            {entries.length > 0 && <><h3>{t('loanAccount')}</h3><ul className="requests">{entries.map((e) => <li key={e.id}><b>{t(`loanEntry.${e.kind}`)}</b><span>{date(e.on)}{e.note && ` · ${e.note}`}</span><b className="status">{money(e.amount)}</b></li>)}</ul></>}
            {plan.length > 0 && <><h3>{t('stillToCome')}</h3><div className="scroll capped"><table><tbody>{plan.map((p) => <tr key={p.month}><td>{month(p.month)}</td><td className="num">{money(p.amount)}</td><td className="num"><small>{t('leftOver', { amount: money(p.balance) })}</small></td></tr>)}</tbody></table></div></>}
            {can && (
              <div className="actions end">
                {x.status === 'Approved' && <><button type="button" className="danger" onClick={() => setWhat('cancel')}>{t('loan.cancel')}</button><button type="button" onClick={() => setWhat('pay-out')}>{t('loan.pay-out')}</button></>}
                {x.status === 'Running' && <><button type="button" onClick={() => setWhat('plan')}>{t('loan.plan')}</button><button type="button" onClick={() => setWhat('repayments')}>{t('loan.repayments')}</button></>}
              </div>
            )}
          </div>}
          {what === 'cancel' && <p className="wide">{t('loanCancelNote')}</p>}
          {what === 'pay-out' && <><Field label={t('paidOn')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field><p className="wide hint">{t('loanPayOutNote', { amount: money(x.amount) })}</p></>}
          {what === 'repayments' && <>
            <Field label={t('amount')}><input name="amount" type="number" min={0.01} max={early.data?.amount ?? x.balance} step="0.01" required value={amount} onChange={(e) => setAmount(e.target.value)} /></Field><Field label={t('date')}><input name="on" type="date" required max={today()} value={on} onChange={(e) => setOn(e.target.value)} /></Field>
            {early.data && <p className="wide notice">{t('earlyNote', { amount: money(early.data.amount) })}{early.data.interestBack > 0 && ` ${t('earlyBack', { amount: money(early.data.interestBack) })}`} <button type="button" className="link" onClick={() => setAmount(String(early.data!.amount))}>{t('payAll')}</button></p>}
            <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} /></Field></div>
          </>}
          {what === 'plan' && <>
            <Field label={t('installment')}><input name="installment" type="number" min={1} max={x.balance} step="0.01" required defaultValue={x.installment} /></Field><Field label={t('nextInstallment')}><input name="nextMonth" type="month" required defaultValue={nextMonth()} /></Field>
          </>}
        </>
      )}</Loaded>
    </FormDialog>
  );
}
