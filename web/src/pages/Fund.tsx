import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, download, useApi, type FundAccount, type FundKind, type FundOverview, type Me } from '../api';
import { useI18n } from '../i18n';
import { addDays, Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, today, useMoney, useSave, useSend, type Choice } from '../ui';

/** All accounts of the provident fund, and the interest that was given. */
export function Fund({ canEdit }: { canEdit: boolean }) {
  const { t, n, month } = useI18n();
  const money = useMoney();
  const fund = useApi<FundOverview>('/payroll/fund');
  const [open, setOpen] = useState<'entry' | 'interest'>();
  const [search, setSearch] = useState('');
  const excel = useSend(() => download('/payroll/fund/balances.xlsx', `provident-fund-${today()}.xlsx`));
  const takeBack = useSend((id: string) => api.remove(`/payroll/fund/interest/${id}`));
  return (
    <Loaded query={fund}>{({ accounts, interests }) => {
      const sum = (part: (a: FundOverview['accounts'][number]) => number) => accounts.reduce((all, a) => all + part(a), 0);
      const shown = accounts.filter((a) => `${a.name} ${a.employeeNo}`.toLowerCase().includes(search.trim().toLowerCase()));
      return (
        <>
          <div className="kpis sums">
            <Card><span>{t('fund.together')}</span><strong>{money(sum((a) => a.own + a.employer))}</strong></Card>
            <Card><span>{t('fund.own')}</span><strong>{money(sum((a) => a.own))}</strong></Card>
            <Card><span>{t('fund.employer')}</span><strong>{money(sum((a) => a.employer))}</strong></Card>
            <Card><span>{t('fund.accounts')}</span><strong>{n(accounts.length)}</strong></Card>
          </div>
          <Card title={t('fund.accounts')} actions={<><button disabled={excel.isPending || accounts.length === 0} onClick={() => excel.mutate(undefined)}>{t('excel')}</button>
            {canEdit && <button className="primary" onClick={() => setOpen('entry')}>{t('fund.add')}</button>}</>}>
            <p className="hint">{t('fund.note')}</p>
            <ErrorNote error={excel.error} />
            {accounts.length === 0 ? <p className="empty">{t('fund.none')}</p> : (
              <>
                <div className="filters"><input type="search" aria-label={t('search')} placeholder={t('search')} value={search} onChange={(e) => setSearch(e.target.value)} /></div>
                <div className="scroll"><table>
                  <thead><tr><th>{t('employee')}</th><th>{t('department')}</th><th className="num">{t('fund.own')}</th><th className="num">{t('fund.employer')}</th><th className="num">{t('fund.together')}</th></tr></thead>
                  <tbody>{shown.slice(0, 500).map((a) => (
                    <tr key={a.id}><td><Link to={`/payroll/fund/${a.id}`}>{a.name}</Link><br /><small>{a.employeeNo}</small></td><td>{a.hasLeft ? <span className="status">{t('fund.left')}</span> : a.department}</td>
                      <td className="num">{money(a.own)}</td><td className="num">{money(a.employer)}</td><td className="num"><b>{money(a.own + a.employer)}</b></td></tr>
                  ))}</tbody>
                </table></div>
                {shown.length > 500 && <p className="hint">{t('firstShown', { n: 500, of: shown.length })}</p>}
              </>
            )}
          </Card>
          <Card title={t('fund.interest')} actions={canEdit && <button onClick={() => setOpen('interest')}>{t('fund.giveInterest')}</button>}>
            <p className="hint">{t('fund.interestNote')}</p>
            <ErrorNote error={takeBack.error} />
            {interests.length === 0 ? <p className="empty">{t('fund.noInterest')}</p> : (
              <div className="scroll"><table>
                <thead><tr><th>{t('fund.months')}</th><th className="num">{t('fund.rate')}</th><th className="num">{t('peopleCount')}</th><th className="num">{t('amount')}</th><th>{t('enteredBy')}</th><th /></tr></thead>
                <tbody>{interests.map((i, k) => (
                  <tr key={i.id}><td>{month(i.from)} – {month(i.until)}</td><td className="num">{n(i.percent)}%</td><td className="num">{n(i.people)}</td><td className="num">{money(i.total)}</td><td>{i.byName}</td>
                    <td className="row-actions">{canEdit && k === 0 && <button className="link" disabled={takeBack.isPending} onClick={() => takeBack.mutate(i.id)}>{t('fund.takeBack')}</button>}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </Card>
          {open === 'entry' && <EntryDialog onClose={() => setOpen(undefined)} />}
          {open === 'interest' && <InterestDialog after={interests[0]?.until} onClose={() => setOpen(undefined)} />}
        </>
      );
    }}</Loaded>
  );
}

const byHand: FundKind[] = ['Opening', 'Withdrawal', 'PaidOut', 'Correction'];

function EntryDialog({ person: fixed, onClose }: { person?: Choice; onClose: () => void }) {
  const { t } = useI18n();
  const [person, setPerson] = useState<Choice | null>(fixed ?? null);
  const [kind, setKind] = useState<FundKind>('Opening');
  const save = useSave((form) => api.post('/payroll/fund/entries', { employmentId: person!.id, on: form.get('on'), kind, own: Number(form.get('own')), employer: Number(form.get('employer')), note: form.get('note') }), onClose);
  const min = kind === 'Correction' ? undefined : 0;
  return (
    <FormDialog title={t('fund.add')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending || !person} onSubmit={(form) => save.mutate(form)}>
      {!fixed && <PersonPicker label={t('employee')} own value={person} onChange={setPerson} />}
      <Field label={t('kind')}><select value={kind} onChange={(e) => setKind(e.target.value as FundKind)}>{byHand.map((k) => <option key={k} value={k}>{t(`fund.kind.${k}`)}</option>)}</select></Field>
      <Field label={t('date')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field>
      <Field label={t('fund.own')}><input name="own" type="number" step="0.01" min={min} required defaultValue={0} /></Field>
      <Field label={t('fund.employer')}><input name="employer" type="number" step="0.01" min={min} required defaultValue={0} /></Field>
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} required={kind === 'Correction'} /></Field></div>
      <p className="wide hint">{t(`fund.kind.${kind}.note`)}</p>
    </FormDialog>
  );
}

const monthsOn = (month: string, by: number) => { const d = new Date(`${month}-01T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() + by); return d.toISOString().slice(0, 7); };

function InterestDialog({ after, onClose }: { after?: string; onClose: () => void }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const last = addDays(today().slice(0, 8) + '01', -1).slice(0, 7);
  const [form, setForm] = useState(() => { const from = after ? monthsOn(after.slice(0, 7), 1) : monthsOn(last, -11); const to = monthsOn(from, 11); return { from, until: to < last ? to : last, percent: '' }; });
  const body = { from: `${form.from}-01`, until: `${form.until}-01`, percent: Number(form.percent) };
  const [shown, setShown] = useState<{ people: number; total: number }>();
  const check = useSend(() => api.post<{ people: number; total: number }>('/payroll/fund/interest/check', body), setShown);
  const give = useSave(() => api.post('/payroll/fund/interest', body), onClose);
  const set = (part: Partial<typeof form>) => { setForm({ ...form, ...part }); setShown(undefined); };
  return (
    <FormDialog title={t('fund.giveInterest')} submit={t(shown ? 'fund.giveInterest' : 'calculate')} onClose={onClose} error={check.error ?? give.error} busy={check.isPending || give.isPending || shown?.people === 0}
      onSubmit={(data) => (shown ? give.mutate(data) : check.mutate(undefined))}>
      <Field label={t('fund.firstMonth')}><input type="month" required value={form.from} max={last} onChange={(e) => set({ from: e.target.value })} /></Field>
      <Field label={t('fund.lastMonth')}><input type="month" required value={form.until} min={form.from} max={last} onChange={(e) => set({ until: e.target.value })} /></Field>
      <Field label={t('fund.rateYear')}><input type="number" required min={0.01} max={50} step="0.01" value={form.percent} onChange={(e) => set({ percent: e.target.value })} /></Field>
      {shown && <p className="wide notice">{t('fund.wouldGive', { n: n(shown.people), amount: money(shown.total) })}</p>}
      <p className="wide hint">{t('fund.interestHow')}</p>
    </FormDialog>
  );
}

/** One account from the first line to the last, also for the person it belongs to. */
export function FundPage({ me }: { me: Me }) {
  const { id } = useParams();
  const { t, date } = useI18n();
  const money = useMoney();
  const account = useApi<FundAccount>(`/payroll/fund/${id}`);
  const [adding, setAdding] = useState(false);
  const remove = useSend((entry: string) => api.remove(`/payroll/fund/entries/${entry}`));
  const own = id === me.employmentId;
  return (
    <>
      <Link to={own ? '/pay' : '/payroll?tab=fund'}>{t(own ? 'myPay' : 'payroll.fund')}</Link>
      <Loaded query={account}>{(a) => (
        <Page title={`${t('fund')}: ${a.fullName}`} note={t(a.isMember ? 'fund.member' : 'fund.notMember')} actions={<>
          <button onClick={() => window.print()}>{t('print')}</button>{me.roles.includes('Payroll') && !own && <button className="primary" onClick={() => setAdding(true)}>{t('fund.add')}</button>}
        </>}>
          <Card title={t('fund.balance')}>
            <Facts items={[[t('employeeNo'), a.employeeNo], [t('department'), a.department], [t('fund.no'), a.fundNo], [t('fund.own'), money(a.own)], [t('fund.employer'), money(a.employer)], [t('fund.together'), <b>{money(a.own + a.employer)}</b>]]} />
          </Card>
          <Card title={t('fund.statement')}>
            <ErrorNote error={remove.error} />
            {a.entries.length === 0 ? <p className="empty">{t('fund.empty')}</p> : (
              <div className="scroll"><table>
                <thead><tr><th>{t('date')}</th><th>{t('kind')}</th><th className="num">{t('fund.own')}</th><th className="num">{t('fund.employer')}</th><th className="num">{t('fund.balance')}</th><th /></tr></thead>
                <tbody>{a.entries.map((e) => (
                  <tr key={e.id}><td>{date(e.on)}</td><td>{t(`fund.kind.${e.kind}`)}{e.note && <small> · {e.note}</small>}</td><td className="num">{money(e.own)}</td><td className="num">{money(e.employer)}</td><td className="num"><b>{money(e.balance)}</b></td>
                    <td className="row-actions">{e.canRemove && <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(e.id)}>{t('remove')}</button>}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </Card>
          {adding && <EntryDialog person={{ id: a.id, name: a.fullName }} onClose={() => setAdding(false)} />}
        </Page>
      )}</Loaded>
    </>
  );
}
