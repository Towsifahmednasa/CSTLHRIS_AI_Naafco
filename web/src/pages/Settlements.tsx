import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, download, useApi, type LeavingRule, type Me, type Settlement, type SettlementEntry, type SettlementRow, type SettlementRules, type SettlementSheet } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Status, today, useMoney, useSave, useSend } from '../ui';
import { Letterhead } from './Company';
import { DueMark } from './Matters';

/** Everybody who leaves, and how far their last account is. */
export function Settlements() {
  const { t, date } = useI18n();
  const money = useMoney();
  const rows = useApi<SettlementRow[]>('/payroll/settlements');
  const excel = useSend(() => download('/payroll/settlements/export.xlsx', 'final-settlements.xlsx'));
  return (
    <Card title={t('settle.list')} actions={<button disabled={excel.isPending} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>}>
      <p className="hint">{t('settle.listNote')}</p>
      <ErrorNote error={excel.error} />
      <Loaded query={rows}>{(list) => list.length === 0 ? <p className="empty">{t('settle.none')}</p> : (
        <div className="scroll"><table>
          <thead><tr><th>{t('name')}</th><th>{t('lastDay')}</th><th>{t('reason')}</th><th>{t('settle.due')}</th><th className="num">{t('settle.net')}</th><th>{t('state')}</th></tr></thead>
          <tbody>{list.map((r) => (
            <tr key={r.id}>
              <td><Link to={`/payroll/settlements/${r.id}`}>{r.fullName}</Link><small> · {r.employeeNo}</small></td><td>{date(r.lastDay)}</td><td>{r.reason ?? '–'}</td>
              <td>{r.state === 'Paid' ? `${t('paidOn')}: ${date(r.paidOn!)}` : <>{date(r.due)} <DueMark due={r.due} today={today()} /></>}</td>
              <td className="num">{r.net === null ? '–' : <b>{money(r.net)}</b>}</td><td>{r.state ? <Status value={r.state} /> : <span className="status">{t('settle.notStarted')}</span>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
    </Card>
  );
}

/** What is paid and what is kept back, line by line. */
export function SettlementLines({ sheet, net }: { sheet: SettlementSheet; net: number }) {
  const { t, n, language, money: write } = useI18n();
  const money = (value: number) => write(value, sheet.currency);
  const sides = [['settle.toPay', sheet.lines.filter((l) => l.amount >= 0)], ['settle.kept', sheet.lines.filter((l) => l.amount < 0)]] as const;
  return (
    <>
      <div className="columns">
        {sides.map(([title, lines]) => (
          <table key={title}>
            <thead><tr><th>{t(title)}</th><th className="num">{t('amount')}</th></tr></thead>
            <tbody>
              {lines.map((l, i) => (
                <tr key={i}>
                  <td>{t(`settle.kind.${l.kind}`)}<small>{[(language === 'bn' && l.nameBn) || l.name, l.days !== null && t('settle.daysAt', { n: l.days, rate: money(l.rate ?? 0) }), l.isChanged && t('settle.changed')].filter(Boolean).map((x) => ` · ${x}`)}</small></td>
                  <td className="num">{money(Math.abs(l.amount))}</td>
                </tr>
              ))}
              <tr><th>{t('total')}</th><th className="num">{money(Math.abs(lines.reduce((sum, l) => sum + l.amount, 0)))}</th></tr>
            </tbody>
          </table>
        ))}
      </div>
      <p className="net"><span>{t(net < 0 ? 'settle.owes' : 'settle.net')}</span><strong>{money(Math.abs(net))}</strong></p>
      {(sheet.fund > 0 || sheet.loansLeft > 0) && <p className="hint">{[sheet.fund > 0 && t('settle.fund', { amount: money(sheet.fund) }), sheet.loansLeft > 0 && t('settle.loansLeft', { amount: money(sheet.loansLeft) })].filter(Boolean).join(' ')}</p>}
      {sheet.countedYears === 0 && <p className="hint">{t('settle.noYears', { years: n(sheet.years), months: n(sheet.months) })}</p>}
    </>
  );
}

export function SettlementFacts({ sheet: s, reason }: { sheet: SettlementSheet; reason: string | null }) {
  const { t, n, date, money } = useI18n();
  return (
    <Facts items={[
      [t('name'), <b>{s.name}</b>], [t('employeeNo'), s.employeeNo], [t('position'), s.position], [t('department'), s.department], [t('hireDate'), date(s.hireDate)], [t('lastDay'), date(s.lastDay)], [t('reason'), reason],
      [t('settle.service'), t('settle.serviceOf', { years: n(s.years), months: n(s.months), counted: n(s.countedYears) })], [t('basicSalary'), money(s.basic, s.currency)], [t('grossSalary'), money(s.gross, s.currency)],
      [t('settle.notice'), s.noticeNeeded === null ? t('settle.noNoticeNeeded') : `${s.noticeGiven === null ? '?' : n(s.noticeGiven)} / ${t('nDays', { n: s.noticeNeeded })}${s.noticeOn ? ` (${date(s.noticeOn)})` : ''}`],
      [t('payMethod'), <>{t(s.method)}{s.method !== 'Cash' && ` · ${[s.bankName, s.accountNo].filter(Boolean).join(' ')}`}</>],
    ]} />
  );
}

export function SettlementPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, date, language } = useI18n();
  const settlement = useApi<Settlement>(`/payroll/settlements/${id}`);
  const [step, setStep] = useState<'edit' | 'submit' | 'pay'>();
  const canEdit = me.roles.includes('Payroll') && me.employmentId !== id;
  const send = useSave((form) => api.post(`/payroll/settlements/${id}/${step}`, step === 'pay' ? { paidOn: form.get('paidOn') } : {}), () => setStep(undefined));
  return (
    <>
      <Link to="/payroll?tab=settlements">{t('payroll.settlements')}</Link>
      <Loaded query={settlement}>{(s) => (
        <Page title={`${t('settle.one')}: ${s.sheet.name}`} note={<>{s.state ? <Status value={s.state} /> : t('settle.notStarted')}{s.paidOn && ` · ${t('paidOn')}: ${date(s.paidOn)}`}</>}
          actions={<>
            {s.requestId && <Link className="button" to={`/approvals/${s.requestId}`}>{t('seeApproval')}</Link>}
            <button onClick={() => window.print()}>{t('print')}</button>
            {canEdit && s.isOpen && <><button onClick={() => setStep('edit')}>{t('settle.edit')}</button>
              <button className="primary" disabled={s.sheet.issues.some((i) => i === 'NoSalary' || i === 'SalaryOpen')} onClick={() => setStep('submit')}>{t('submit')}</button></>}
            {canEdit && s.state === 'Approved' && <button className="primary" onClick={() => setStep('pay')}>{t('markPaid')}</button>}
          </>}>
          {s.isOpen && s.sheet.issues.length > 0 && (
            <Card title={t('toCheck')}><ul className="requests">{s.sheet.issues.map((i) => <li key={i}><span>{t(`settle.issue.${i}`)}</span><span className={`status ${i === 'NoSalary' || i === 'SalaryOpen' ? 'bad' : 'wait'}`}>!</span></li>)}</ul></Card>
          )}
          {s.points.length > 0 && <Card title={t('asset.clearance')}><ul className="requests">{s.points.map((p, i) => <li key={i}><b>{t(`asset.point.${p.kind}`)}</b><span>{p.name}</span>{p.link && <Link to={p.link}>{t('open')}</Link>}</li>)}</ul></Card>}
          <section className="card payslip">
            <header className="card-head"><div><Letterhead name={s.company} bangla={language === 'bn'} /><p>{t('settle.one')}</p></div>{s.paidOn && <p>{t('paidOn')}: {date(s.paidOn)}</p>}</header>
            <SettlementFacts sheet={s.sheet} reason={s.reason} />
            <SettlementLines sheet={s.sheet} net={s.net} />
            {s.entry.note && <p>{t('note')}: {s.entry.note}</p>}
            <div className="signatures"><span>{t('settle.signedFor')}</span><span>{t('settle.signedBy')}</span></div>
          </section>
          {s.isOpen && <p className="hint">{t('settle.openNote')}</p>}
          {step === 'edit' && <Entry settlement={s} onClose={() => setStep(undefined)} />}
          {step && step !== 'edit' && (
            <FormDialog title={t(step === 'pay' ? 'markPaid' : 'submit')} submit={t(step === 'pay' ? 'markPaid' : 'submit')} onClose={() => setStep(undefined)} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
              <p className="wide">{t(step === 'pay' ? 'settle.payNote' : 'settle.submitNote')}</p>
              {step === 'pay' && <Field label={t('paidOn')}><input name="paidOn" type="date" required min={s.sheet.lastDay} max={today()} defaultValue={today()} /></Field>}
            </FormDialog>
          )}
        </Page>
      )}</Loaded>
    </>
  );
}

/** Days that differ from the rules, what else is paid or kept back, and the tax. */
function Entry({ settlement: s, onClose }: { settlement: Settlement; onClose: () => void }) {
  const { t } = useI18n();
  const [others, setOthers] = useState(s.entry.others ?? []);
  const maybe = (form: FormData, key: string) => (form.get(key) ? Number(form.get(key)) : null);
  const save = useSave((form) => api.put(`/payroll/settlements/${s.id}`, {
    serviceDays: maybe(form, 'serviceDays'), noticeDays: maybe(form, 'noticeDays'), tax: Number(form.get('tax') || 0), note: String(form.get('note') || '') || null, others,
    leave: s.leave.flatMap((l) => { const days = maybe(form, `leave.${l.leaveTypeId}`); return days === null ? [] : [{ leaveTypeId: l.leaveTypeId, days }]; }),
  } satisfies SettlementEntry), onClose);
  const set = (index: number, part: Partial<(typeof others)[number]>) => setOthers(others.map((o, i) => (i === index ? { ...o, ...part } : o)));
  const days = (name: string, label: string, value: number | null | undefined) => <Field label={label}><input name={name} type="number" min={0} max={10000} step="0.01" placeholder={t('settle.byRule')} defaultValue={value ?? ''} /></Field>;
  return (
    <FormDialog isWide title={t('settle.edit')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <p className="wide hint">{t('settle.editNote')}</p>
      {days('serviceDays', t('settle.serviceDays'), s.entry.serviceDays)}
      {s.sheet.noticeNeeded !== null && days('noticeDays', t('settle.noticeDays'), s.entry.noticeDays)}
      {s.leave.map((l) => <div key={l.leaveTypeId}>{days(`leave.${l.leaveTypeId}`, t('settle.leaveDays', { name: l.name, n: l.days }), s.entry.leave?.find((x) => x.leaveTypeId === l.leaveTypeId)?.days)}</div>)}
      <Field label={t('settle.tax')}><input name="tax" type="number" min={0} step="0.01" defaultValue={s.entry.tax || ''} /></Field>
      <fieldset className="wide">
        <legend>{t('settle.others')}</legend>
        {others.map((o, i) => (
          <div key={i} className="criterion">
            <input aria-label={t('settle.what')} placeholder={t('settle.what')} required maxLength={200} value={o.name} onChange={(e) => set(i, { name: e.target.value })} />
            <input className="number" aria-label={t('amount')} type="number" step="0.01" required value={o.amount || ''} onChange={(e) => set(i, { amount: Number(e.target.value) })} />
            <button type="button" className="link" onClick={() => setOthers(others.filter((_, k) => k !== i))}>{t('remove')}</button>
          </div>
        ))}
        <button type="button" className="link" onClick={() => setOthers([...others, { name: '', amount: 0 }])}>{t('settle.addOther')}</button>
        <p className="hint">{t('settle.othersNote')}</p>
      </fieldset>
      <div className="wide"><Field label={t('note')}><textarea name="note" rows={2} maxLength={1000} defaultValue={s.entry.note ?? ''} /></Field></div>
    </FormDialog>
  );
}

type Answer = { rules: SettlementRules; reasons: { code: string; name: string }[] };

export function SettlementRulesCard({ canEdit }: { canEdit: boolean }) {
  const answer = useApi<Answer>('/payroll/settlements/rules');
  return <Loaded query={answer}>{(a) => <Rules key={JSON.stringify(a)} {...a} canEdit={canEdit} />}</Loaded>;
}

function Rules({ rules, reasons, canEdit }: Answer & { canEdit: boolean }) {
  const { t, n } = useI18n();
  const [leaving, setLeaving] = useState(rules.leaving);
  const [editing, setEditing] = useState<LeavingRule>();
  const save = useSave((form) => api.put('/payroll/settlements/rules', {
    leaving, hasGratuity: form.has('hasGratuity'), payBase: form.get('payBase'),
    ...Object.fromEntries(numbers.map(([key]) => [key, Number(form.get(key))])),
  }));
  const numbers = [['gratuityFromYears', 0, 50, 1], ['gratuityDays', 0, 365, 0.5], ['gratuityLongYears', 0, 50, 1], ['gratuityLongDays', 0, 365, 0.5], ['roundsUpAfterMonths', 0, 12, 1], ['dueInDays', 1, 365, 1]] as const;
  const field = ([key, min, max, step]: (typeof numbers)[number]) => <Field key={key} label={t(`settle.rule.${key}`)}><input name={key} type="number" min={min} max={max} step={step} required disabled={!canEdit} defaultValue={rules[key]} /></Field>;
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <p className="notice">{t('settle.lawNote')}</p>
      <Card title={t('settle.byReason')}>
        <div className="scroll"><table>
          <thead><tr><th>{t('reason')}</th><th>{t('settle.forYears')}</th><th>{t('settle.notice')}</th><th>{t('settle.gratuity')}</th><th /></tr></thead>
          <tbody>{reasons.map(({ code, name }) => {
            const r = leaving.find((x) => x.reasonCode === code);
            return (
              <tr key={code}><td><b>{name}</b></td>
                <td>{r?.steps.length ? r.steps.map((s) => t('settle.step', { years: n(s.fromYears), days: n(s.daysPerYear) })).join(' · ') : r ? t('settle.nothing') : <span className="status wait">{t('settle.noRule')}</span>}</td>
                <td>{r && r.notice !== 'Nobody' ? `${t(`settle.side.${r.notice}`)}: ${t('nDays', { n: r.noticeDays })}` : '–'}</td><td>{r && t(r.countsGratuity ? 'yes' : 'no')}</td>
                <td>{canEdit && <button type="button" className="link" onClick={() => setEditing(r ?? { reasonCode: code, steps: [], notice: 'Nobody', noticeDays: 0, countsGratuity: true })}>{t('edit')}</button>}</td></tr>
            );
          })}</tbody>
        </table></div>
      </Card>
      <Card title={t('settle.gratuity')}>
        <Check name="hasGratuity" on={rules.hasGratuity} disabled={!canEdit}>{t('settle.rule.hasGratuity')}</Check>
        <div className="form">{numbers.slice(0, 4).map(field)}</div>
      </Card>
      <Card title={t('settle.counting')}>
        <div className="form">
          <Field label={t('settle.rule.payBase')}><select name="payBase" disabled={!canEdit} defaultValue={rules.payBase}><option value="Basic">{t('basicSalary')}</option><option value="Gross">{t('grossSalary')}</option></select></Field>
          {numbers.slice(4).map(field)}
        </div>
        <ErrorNote error={save.error} />
        {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
      </Card>
      {editing && <ReasonRule rule={editing} name={reasons.find((r) => r.code === editing.reasonCode)!.name} onClose={() => setEditing(undefined)}
        onDone={(r) => { setLeaving([...leaving.filter((x) => x.reasonCode !== r.reasonCode), r]); setEditing(undefined); }} />}
    </form>
  );
}

/** Changes one row of the table. The table itself is saved with the button below it. */
function ReasonRule({ rule, name, onClose, onDone }: { rule: LeavingRule; name: string; onClose: () => void; onDone: (rule: LeavingRule) => void }) {
  const { t } = useI18n();
  const [steps, setSteps] = useState(rule.steps);
  const set = (index: number, part: Partial<(typeof steps)[number]>) => setSteps(steps.map((s, i) => (i === index ? { ...s, ...part } : s)));
  return (
    <FormDialog title={name} submit={t('settle.take')} onClose={onClose} error={null} busy={false}
      onSubmit={(form) => onDone({ ...rule, steps, notice: form.get('notice') as LeavingRule['notice'], noticeDays: Number(form.get('noticeDays')), countsGratuity: form.has('countsGratuity') })}>
      <fieldset className="wide">
        <legend>{t('settle.forYears')}</legend>
        {steps.map((s, i) => (
          <div key={i} className="criterion">
            <Field label={t('settle.fromYears')}><input type="number" min={0} max={50} required value={s.fromYears} onChange={(e) => set(i, { fromYears: Number(e.target.value) })} /></Field>
            <Field label={t('settle.daysPerYear')}><input type="number" min={0} max={365} step="0.5" required value={s.daysPerYear} onChange={(e) => set(i, { daysPerYear: Number(e.target.value) })} /></Field>
            <button type="button" className="link" onClick={() => setSteps(steps.filter((_, k) => k !== i))}>{t('remove')}</button>
          </div>
        ))}
        <button type="button" className="link" onClick={() => setSteps([...steps, { fromYears: Math.max(0, ...steps.map((s) => s.fromYears + 1)), daysPerYear: 0 }])}>{t('addLevel')}</button>
      </fieldset>
      <Field label={t('settle.whoGives')}><select name="notice" defaultValue={rule.notice}>{(['Nobody', 'Employee', 'Company'] as const).map((s) => <option key={s} value={s}>{t(`settle.side.${s}`)}</option>)}</select></Field>
      <Field label={t('settle.rule.noticeDays')}><input name="noticeDays" type="number" min={0} max={365} required defaultValue={rule.noticeDays} /></Field>
      <div className="wide"><Check name="countsGratuity" on={rule.countsGratuity}>{t('settle.countsGratuity')}</Check></div>
    </FormDialog>
  );
}
