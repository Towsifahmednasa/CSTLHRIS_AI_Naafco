import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, download, useApi, type ExtraPayment, type ExtraRow, type LineProblem, type Me, type PaySetup } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Status, today, useMessage, useMoney, useSave, useSend } from '../ui';
import { Problems } from './Salary';

/** A payment that waits for nothing can change; so can one that came back. */
const isOpen = (e: { state: string; request: string | null }) => e.state === 'Draft' || (e.state === 'Submitted' && (e.request === 'Returned' || e.request === 'Rejected'));

/** Money outside of the monthly salary, such as a festival bonus. */
export function Extras({ canEdit }: { canEdit: boolean }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const list = useApi<ExtraRow[]>('/payroll/extras');
  const [adding, setAdding] = useState(false);
  return (
    <Card title={t('payroll.extras')} actions={canEdit && <button className="primary" onClick={() => setAdding(true)}>{t('extra.new')}</button>}>
      <p className="hint">{t('extra.note')}</p>
      <Loaded query={list}>{(rows) => rows.length === 0 ? <p className="empty">{t('extra.none')}</p> : (
        <div className="scroll"><table>
          <thead><tr><th>{t('name')}</th><th>{t('month')}</th><th>{t('component')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('amount')}</th><th>{t('state')}</th></tr></thead>
          <tbody>{rows.map((e) => (
            <tr key={e.id}><td><Link to={`/payroll/extras/${e.id}`}>{e.name}</Link></td><td>{month(e.month)}</td><td>{e.component}</td><td className="num">{n(e.people)}</td><td className="num"><b>{money(e.total)}</b></td>
              <td><Status value={e.request === 'Returned' || e.request === 'Rejected' ? e.request : e.state} /></td></tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {adding && <ExtraDialog onClose={() => setAdding(false)} />}
    </Card>
  );
}

function ExtraDialog({ old, onClose }: { old?: ExtraPayment; onClose: () => void }) {
  const { t } = useI18n();
  const navigate = useNavigate();
  const setup = useApi<PaySetup>('/payroll/setup');
  const [by, setBy] = useState<'rule' | 'list'>(old ? 'list' : 'rule');
  const [problems, setProblems] = useState<LineProblem[]>([]);
  const save = useSend((form: FormData) => {
    const body = {
      name: form.get('name'), month: `${form.get('month')}-01`, componentId: form.get('componentId'), base: form.get('base') ?? 'Basic', percent: by === 'rule' ? Number(form.get('percent')) : null,
      minServiceMonths: Number(form.get('minServiceMonths') ?? 0), text: by === 'list' ? form.get('text') : null,
    };
    return old ? api.put<{ id: string | null; problems: LineProblem[] }>(`/payroll/extras/${old.id}`, body) : api.post<{ id: string | null; problems: LineProblem[] }>('/payroll/extras', body);
  }, (saved) => { setProblems(saved.problems); if (saved.id) { onClose(); navigate(`/payroll/extras/${saved.id}`); } });
  const earnings = setup.data?.components.filter((c) => c.use === 'None' && c.rules.kind === 'Earning' && c.rules.isActive) ?? [];
  return (
    <FormDialog title={t(old ? 'extra.change' : 'extra.new')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !setup.data} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={old?.name} placeholder={t('extra.example')} /></Field>
      <Field label={t('extra.month')}><input name="month" type="month" required defaultValue={(old?.month ?? today()).slice(0, 7)} /></Field>
      <Field label={t('component')}><select key={earnings.length} name="componentId" required defaultValue={old?.componentId ?? ''}><option value="">{t('choose')}</option>{earnings.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
      <Field label={t('extra.who')}><select value={by} onChange={(e) => setBy(e.target.value as 'rule')}><option value="rule">{t('extra.byRule')}</option><option value="list">{t('extra.byList')}</option></select></Field>
      {by === 'rule' ? (
        <>
          <Field label={t('extra.base')}><select name="base"><option value="Basic">{t('basicSalary')}</option><option value="Gross">{t('grossSalary')}</option></select></Field>
          <Field label={t('share.percent')}><input name="percent" type="number" required min={0.01} max={1000} step="0.01" defaultValue={100} /></Field>
          <Field label={t('minServiceMonths')}><input name="minServiceMonths" type="number" required min={0} max={240} defaultValue={6} /></Field>
        </>
      ) : <div className="wide"><Field label={t('extra.lines')}><textarea name="text" rows={8} required defaultValue={old?.lines.map((l) => `${l.employeeNo}, ${l.amount}`).join('\n')} placeholder="E-1001, 25000" /></Field></div>}
      {problems.length > 0 && <div className="wide"><Problems list={problems} /></div>}
      <p className="wide hint">{t('extra.how')}</p>
    </FormDialog>
  );
}

type Step = 'submit' | 'pay' | 'take-back' | 'remove';

export function ExtraPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, n, month, date } = useI18n();
  const money = useMoney();
  const navigate = useNavigate();
  const message = useMessage();
  const extra = useApi<ExtraPayment>(`/payroll/extras/${id}`);
  const [step, setStep] = useState<Step | 'edit'>();
  const canEdit = me.roles.includes('Payroll');
  const send = useSave((form) => step === 'remove' ? api.remove(`/payroll/extras/${id}`) : api.post(`/payroll/extras/${id}/${step}`, step === 'pay' ? { paidOn: form.get('paidOn') } : {}), () => {
    if (step === 'submit') message(t('sent'));
    if (step === 'remove') navigate('/payroll?tab=extras');
    setStep(undefined);
  });
  const file = useSend((method: string) => download(`/payroll/extras/${id}/bank?method=${method}`, `${method.toLowerCase()}-${extra.data!.month.slice(0, 7)}-extra`));
  return (
    <>
      <Link to="/payroll?tab=extras">{t('payroll.extras')}</Link>
      <Loaded query={extra}>{(e) => {
        const done = e.state === 'Approved' || e.state === 'Paid';
        const methods = [...new Set(e.lines.map((l) => l.method))];
        const label = (s: Step) => t(s === 'submit' ? 'submit' : s === 'pay' ? 'markPaid' : s === 'remove' ? 'remove' : 'extra.takeBack');
        return (
          <Page title={e.name} note={<><Status value={e.state} />{e.paidOn && ` · ${t('paidOn')}: ${date(e.paidOn)}`}</>} actions={<>
            {e.requestId && <Link className="button" to={`/approvals/${e.requestId}`}>{t('seeApproval')}</Link>}
            {canEdit && isOpen(e) && <><button className="danger" onClick={() => setStep('remove')}>{t('remove')}</button><button onClick={() => setStep('edit')}>{t('edit')}</button><button className="primary" onClick={() => setStep('submit')}>{t('submit')}</button></>}
            {canEdit && e.state === 'Approved' && <><button className="danger" onClick={() => setStep('take-back')}>{t('extra.takeBack')}</button><button className="primary" onClick={() => setStep('pay')}>{t('markPaid')}</button></>}
          </>}>
            <Card><Facts items={[[t('extra.month'), month(e.month)], [t('component'), e.component], [t('peopleCount'), n(e.lines.length)], [t('amount'), <b>{money(e.total)}</b>]]} /></Card>
            <Card title={t('files')}>
              {!done ? <p className="hint">{t('filesLater')}</p> : <div className="actions">{methods.map((m) => <button key={m} disabled={file.isPending} onClick={() => file.mutate(m)}>{t(m === 'Bank' ? 'bankFile' : m === 'Cash' ? 'cashFile' : 'walletFile')}</button>)}</div>}
              <ErrorNote error={file.error} />
            </Card>
            <Card title={t('extra.people')}>
              <div className="scroll"><table>
                <thead><tr><th>{t('employee')}</th><th>{t('department')}</th><th>{t('payMethod')}</th><th className="num">{t('amount')}</th></tr></thead>
                <tbody>{e.lines.slice(0, 1000).map((l) => <tr key={l.employmentId}><td>{l.name}<br /><small>{l.employeeNo}</small></td><td>{l.department}</td><td>{t(l.method)}{l.method !== 'Cash' && (l.accountNo ? <small> · {l.accountNo}</small> : <span className="status bad">{t('issue.NoAccount')}</span>)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
              </table></div>
              {e.lines.length > 1000 && <p className="hint">{t('firstShown', { n: 1000, of: e.lines.length })}</p>}
            </Card>
            {step === 'edit' && <ExtraDialog old={e} onClose={() => setStep(undefined)} />}
            {step && step !== 'edit' && (
              <FormDialog title={label(step)} submit={label(step)} onClose={() => setStep(undefined)} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
                <p className="wide">{t(`extra.${step}Note`)}</p>
                {step === 'pay' && <Field label={t('paidOn')}><input name="paidOn" type="date" required max={today()} defaultValue={today()} /></Field>}
              </FormDialog>
            )}
          </Page>
        );
      }}</Loaded>
    </>
  );
}
