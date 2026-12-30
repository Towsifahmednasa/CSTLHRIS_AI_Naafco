import { Link, useParams } from 'react-router-dom';
import { useApi, type ComponentKind, type Me, type Payslip, type PayslipRow, type PersonPay } from '../api';
import { useI18n } from '../i18n';
import { Card, Facts, Loaded, Page, Status, useMoney } from '../ui';
import { Letterhead } from './Company';
import { Salaries } from './Salary';

/** What somebody sees of their own pay: the salary that was agreed, and the payslips. */
export function Pay({ me }: { me: Me }) {
  const { t, month, date } = useI18n();
  const money = useMoney();
  const slips = useApi<PayslipRow[]>('/payroll/payslips');
  const mine = useApi<PersonPay>(`/payroll/people/${me.employmentId}`);
  return (
    <Page title={t('myPay')} note={t('myPayNote')}>
      <Card title={t('payslips')}>
        <Loaded query={slips}>{(list) => list.length === 0 ? <p className="empty">{t('noPayslips')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr><th>{t('month')}</th><th className="num">{t('gross')}</th><th className="num">{t('deductions')}</th><th className="num">{t('net')}</th><th>{t('paidOn')}</th></tr></thead>
              <tbody>
                {list.map((p) => (
                  <tr key={p.id}><td><Link to={`/pay/${p.id}`}>{month(p.month)}</Link></td><td className="num">{money(p.gross)}</td><td className="num">{money(p.deductions)}</td>
                    <td className="num"><b>{money(p.net)}</b></td><td>{date(p.paidOn)}</td></tr>
                ))}
              </tbody>
            </table>
          </div>
        )}</Loaded>
      </Card>
      <Loaded query={mine}>{(p) => <><Salaries person={p} />{p.profile?.inFund && <Card title={t('fund')}><p>{t('fund.mine')} <Link to={`/payroll/fund/${p.id}`}>{t('fund.statement')}</Link></p></Card>}</>}</Loaded>
    </Page>
  );
}

const kinds: ComponentKind[] = ['Earning', 'Deduction', 'EmployerCost'];

export function PayslipPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, n, month, date, language, money: write } = useI18n();
  const slip = useApi<Payslip>(`/payroll/payslips/${id}`);
  return (
    <>
      {me.employmentId && <Link to="/pay">{t('myPay')}</Link>}
      <Loaded query={slip}>{(s) => {
        const money = (value: number) => write(value, s.currency);
        const work = s.figures.taxWork;
        return (
          <Page title={`${t('payslip')}: ${month(s.month)}`} note={s.person.name} actions={<button className="primary" onClick={() => window.print()}>{t('print')}</button>}>
            {s.state !== 'Paid' && <p className="notice">{t('payslipNotFinal')} <Status value={s.state} /></p>}
            <section className="card payslip">
              <header className="card-head"><div><Letterhead name={s.company} bangla={language === 'bn'} /><p>{t('payslip')} · {month(s.month)}</p></div>{s.paidOn && <p>{t('paidOn')}: {date(s.paidOn)}</p>}</header>
              <Facts items={[
                [t('name'), <b>{s.person.name}</b>], [t('employeeNo'), s.person.employeeNo], [t('position'), s.person.position], [t('department'), s.person.department], [t('grade'), s.person.grade],
                [t('daysPaid'), t('daysOf', { n: s.figures.paidDays, of: s.figures.monthDays })],
                [t('payMethod'), <>{t(s.person.method)}{s.person.method !== 'Cash' && ` · ${[s.person.bankName, s.person.accountNo].filter(Boolean).join(' ')}`}{s.person.second && `; ${s.person.second.bankName} ${s.person.second.accountNo} (${s.person.second.percent !== null ? `${n(s.person.second.percent)}%` : money(s.person.second.amount!)})`}</>], [t('taxNo'), s.person.taxNo],
              ]} />
              <div className="columns">
                {kinds.map((kind) => ({ kind, lines: s.lines.filter((l) => l.kind === kind) })).filter((g) => g.lines.length > 0).map(({ kind, lines }) => (
                  <table key={kind}>
                    <thead><tr><th>{t(kind === 'EmployerCost' ? 'employerPays' : kind === 'Earning' ? 'earnings' : 'deductions')}</th><th className="num">{t('amount')}</th></tr></thead>
                    <tbody>
                      {lines.map((l, i) => (
                        <tr key={i}>
                          <td>{l.name}<small>{[l.forMonth && month(l.forMonth), l.quantity !== null && t(l.source === 'Time' && kind === 'Earning' ? 'nHours' : 'nDays', { n: l.quantity }), l.note]
                            .filter(Boolean).map((x) => ` · ${x}`)}</small></td>
                          <td className="num">{money(l.amount)}</td>
                        </tr>
                      ))}
                      <tr><th>{t('total')}</th><th className="num">{money(kind === 'Earning' ? s.gross : kind === 'Deduction' ? s.deductions : s.employerCost)}</th></tr>
                    </tbody>
                  </table>
                ))}
              </div>
              <p className="net"><span>{t('net')}</span><strong>{money(s.net)}</strong></p>
            </section>
            {work && (
              <details className="card">
                <summary>{t('taxExplained')}</summary>
                <table className="compare">
                  <tbody>
                    {([
                      ['taxIncome', work.income], ['taxExempt', -work.exempt], ['taxFree', -work.free], ['taxBefore', work.beforeRebate], ['taxRebate', -work.rebate], ['taxOfYear', work.yearTax],
                      ['taxTaken', -work.withheld],
                    ] as const).map(([key, value]) => <tr key={key}><th>{t(key, { year: `${work.year}–${work.year + 1}` })}</th><td className="num">{money(value)}</td></tr>)}
                    <tr className="changed"><th>{t('taxSpread', { n: work.monthsLeft })}</th><td className="num">{money(s.figures.tax)}</td></tr>
                  </tbody>
                </table>
              </details>
            )}
            {s.issues.length > 0 && <Card title={t('toCheck')}><ul className="requests">{s.issues.map((i) => <li key={i.code}><span>{t(`issue.${i.code}`)}{i.detail && `: ${i.detail}`}</span></li>)}</ul></Card>}
            <p className="hint">{t('payslipNote', { n: n(s.figures.monthDays) })}</p>
          </Page>
        );
      }}</Loaded>
    </>
  );
}
