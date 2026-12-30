import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type BenefitMember, type BenefitPlan, type BenefitRules, type Grade, type Me, type MyBenefits } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, PersonPicker, Tabs, today, useMoney, useSave, type Choice } from '../ui';

const kinds = ['Health', 'Life', 'Accident', 'Meal', 'Transport', 'Phone', 'Childcare', 'Pension', 'Other'] as const;
const tones = { Asked: 'wait', Active: 'good', Declined: 'bad', Ended: '' } as const;
const thisMonth = () => today().slice(0, 7);

export function Benefits({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const sees = me.roles.some((r) => r === 'Payroll' || r === 'HrHead');
  const names = [...(me.employmentId ? [['mine', t('ben.mine')]] : []), ...(sees ? [['members', t('ben.members')], ['plans', t('ben.plans')]] : [])] as ['mine' | 'members' | 'plans', string][];
  const tab = names.find(([key]) => key === params.get('tab'))?.[0] ?? names[0]?.[0];
  const canEdit = me.roles.includes('Payroll');
  return (
    <Page title={t('ben.title')} note={t('ben.note')}>
      {names.length > 1 && <Tabs names={names} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />}
      {tab === 'mine' ? <Mine /> : tab === 'members' ? <Members me={me} canEdit={canEdit} /> : tab === 'plans' && <Plans canEdit={canEdit} />}
    </Page>
  );
}

function StateMark({ state }: { state: BenefitMember['state'] }) {
  const { t } = useI18n();
  return <span className={`status ${tones[state]}`}>{t(`ben.state.${state}`)}</span>;
}

function useSpan() {
  const { t, month } = useI18n();
  return (m: BenefitMember) => m.until ? `${month(m.from)} – ${month(m.until)}` : t('ben.since', { month: month(m.from) });
}

function Mine() {
  const { t, language } = useI18n();
  const money = useMoney();
  const span = useSpan();
  const mine = useApi<MyBenefits>('/benefits/mine');
  const [joining, setJoining] = useState<MyBenefits['plans'][number]>();
  const [ending, setEnding] = useState<BenefitMember>();
  return (
    <Loaded query={mine}>{(b) => (
      <>
        <Card title={t('ben.have')}>
          {b.members.length === 0 ? <p className="empty">{t('ben.haveNone')}</p> : (
            <ul className="requests">{b.members.map((m) => (
              <li key={m.id}><div><b>{m.plan}</b><small>{[span(m), m.memberNo && `${t('ben.memberNo')}: ${m.memberNo}`, m.relatives.map((r) => r.name).join(', '), m.note].filter(Boolean).join(' · ')}</small></div>
                <span>{m.employeeShare > 0 ? t('ben.youPay', { amount: money(m.employeeShare) }) : t('ben.free')}</span><StateMark state={m.state} />
                {(m.state === 'Asked' || m.state === 'Active') && <button className="link" onClick={() => setEnding(m)}>{t(m.state === 'Asked' ? 'ben.takeBack' : 'ben.leave')}</button>}</li>
            ))}</ul>
          )}
        </Card>
        <Card title={t('ben.offered')}>
          {b.plans.length === 0 ? <p className="empty">{t('ben.offeredNone')}</p> : (
            <ul className="requests">{b.plans.map((p) => (
              <li key={p.id}><div><b>{(language === 'bn' && p.rules.nameBn) || p.rules.name}</b><small>{[t(`ben.kind.${p.rules.kind}`), p.rules.provider, p.rules.cover && t('ben.coverOf', { amount: money(p.rules.cover) }), (language === 'bn' && p.rules.aboutBn) || p.rules.about].filter(Boolean).join(' · ')}</small></div>
                <span>{p.rules.employeeShare > 0 ? t('ben.youPay', { amount: money(p.rules.employeeShare) }) : t('ben.free')}{p.rules.employerShare > 0 && <small> · {t('ben.companyPays', { amount: money(p.rules.employerShare) })}</small>}</span>
                {p.isTaken ? <span className="status">{t('ben.taken')}</span> : p.hindrance ? <span className="status">{t(p.hindrance === 'grade' ? 'ben.notGrade' : 'ben.notYet', { n: p.rules.minServiceMonths })}</span> : <button onClick={() => setJoining(p)}>{t('ben.join')}</button>}</li>
            ))}</ul>
          )}
        </Card>
        {joining && <Join plan={joining} family={b.family} onClose={() => setJoining(undefined)} />}
        {ending && <End member={ending} onClose={() => setEnding(undefined)} />}
      </>
    )}</Loaded>
  );
}

function Join({ plan, family, onClose }: { plan: MyBenefits['plans'][number]; family: MyBenefits['family']; onClose: () => void }) {
  const { t, label, language } = useI18n();
  const money = useMoney();
  const [chosen, setChosen] = useState<string[]>([]);
  const r = plan.rules;
  const save = useSave((form) => api.post('/benefits/members', { planId: plan.id, from: `${form.get('from')}-01`, relatives: chosen, note: form.get('note') || null }), onClose);
  return (
    <FormDialog title={`${t('ben.join')}: ${(language === 'bn' && r.nameBn) || r.name}`} submit={t(r.needsYes ? 'submit' : 'ben.join')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('ben.from')}><input name="from" type="month" required min={thisMonth()} defaultValue={thisMonth()} /></Field>
      {r.maxRelatives > 0 && (
        <fieldset className="wide">
          <legend>{t('ben.family', { n: r.maxRelatives })}</legend>
          {family.map((f) => <label key={f.name} className="check"><input type="checkbox" checked={chosen.includes(f.name)} disabled={!chosen.includes(f.name) && chosen.length >= r.maxRelatives}
            onChange={(e) => setChosen(e.target.checked ? [...chosen, f.name] : chosen.filter((x) => x !== f.name))} />{f.name} ({label(`pf.relation.${f.relation}`, f.relation)})</label>)}
          <p className="hint">{t('ben.familyNote')}</p>
        </fieldset>
      )}
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} /></Field></div>
      <p className="wide notice">{t('ben.costs', { amount: money(r.employeeShare + r.perRelative * chosen.length) })}</p>
    </FormDialog>
  );
}

function End({ member, onClose }: { member: BenefitMember; onClose: () => void }) {
  const { t } = useI18n();
  const save = useSave((form) => api.post(`/benefits/members/${member.id}/end`, { month: `${form.get('month') ?? thisMonth()}-01` }), onClose);
  const isAsked = member.state === 'Asked';
  return (
    <FormDialog title={`${t(isAsked ? 'ben.takeBack' : 'ben.leave')}: ${member.plan}`} submit={t(isAsked ? 'ben.takeBack' : 'ben.leave')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      {!isAsked && <Field label={t('ben.lastMonth')}><input name="month" type="month" required defaultValue={thisMonth()} min={member.from.slice(0, 7)} /></Field>}
      <p className="wide hint">{t(isAsked ? 'ben.takeBackNote' : 'ben.leaveNote')}</p>
    </FormDialog>
  );
}

function Members({ me, canEdit }: { me: Me; canEdit: boolean }) {
  const { t, n, language } = useI18n();
  const money = useMoney();
  const span = useSpan();
  const members = useApi<BenefitMember[]>('/benefits/members');
  const plans = useApi<BenefitPlan[]>('/benefits/plans');
  const [deciding, setDeciding] = useState<BenefitMember>();
  const [ending, setEnding] = useState<BenefitMember>();
  const [adding, setAdding] = useState(false);
  const [person, setPerson] = useState<Choice | null>(null);
  const [isYes, setYes] = useState(true);
  const [search, setSearch] = useState('');
  const decide = useSave((form) => deciding!.state === 'Asked' ? api.post(`/benefits/members/${deciding!.id}/decide`, { isYes, memberNo: form.get('memberNo') || null, note: form.get('note') || null })
    : api.put(`/benefits/members/${deciding!.id}/number`, { memberNo: form.get('memberNo') || null }), () => setDeciding(undefined));
  const add = useSave((form) => api.post('/benefits/members', { planId: form.get('planId'), employmentId: person?.id, from: `${form.get('from')}-01`, relatives: [], note: form.get('note') || null }), () => { setAdding(false); setPerson(null); });
  return (
    <Card title={t('ben.members')} actions={canEdit && <button className="primary" onClick={() => setAdding(true)}>{t('ben.addMember')}</button>}>
      <Loaded query={members}>{(list) => list.length === 0 ? <p className="empty">{t('ben.noMembers')}</p> : (
        <>
          <div className="filters"><Field label={t('searchList')}><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field></div>
          <div className="scroll"><table>
            <thead><tr><th>{t('employee')}</th><th>{t('ben.plan')}</th><th>{t('ben.months')}</th><th>{t('ben.familyShort')}</th><th className="num">{t('ben.employeeShare')}</th><th className="num">{t('ben.employerShare')}</th><th>{t('state')}</th><th /></tr></thead>
            <tbody>{list.filter((m) => `${m.employee} ${m.plan} ${m.memberNo ?? ''}`.toLowerCase().includes(search.trim().toLowerCase())).map((m) => (
              <tr key={m.id}><td><b>{m.employee}</b>{m.memberNo && <small> · {m.memberNo}</small>}</td><td>{m.plan}</td><td>{span(m)}</td><td>{m.relatives.length > 0 ? <span title={m.relatives.map((r) => r.name).join(', ')}>{n(m.relatives.length)}</span> : '–'}</td>
                <td className="num">{money(m.employeeShare)}</td><td className="num">{money(m.employerShare)}</td><td><StateMark state={m.state} /></td>
                <td>{canEdit && m.employmentId !== me.employmentId && (m.state === 'Asked' || m.state === 'Active') && <><button className="link" onClick={() => { setYes(true); setDeciding(m); }}>{t(m.state === 'Asked' ? 'ben.decide' : 'edit')}</button>
                  {m.state === 'Active' && <> <button className="link" onClick={() => setEnding(m)}>{t('ben.end')}</button></>}</>}</td></tr>
            ))}</tbody>
          </table></div>
        </>
      )}</Loaded>
      {deciding && (
        <FormDialog title={`${deciding.employee}: ${deciding.plan}`} submit={t('save')} onClose={() => setDeciding(undefined)} error={decide.error} busy={decide.isPending} onSubmit={(form) => decide.mutate(form)}>
          {deciding.note && <p className="wide">{t('note')}: {deciding.note}</p>}
          {deciding.relatives.length > 0 && <p className="wide">{deciding.relatives.map((r) => r.name).join(', ')}</p>}
          {deciding.state === 'Asked' && <Field label={t('ben.decide')}><select value={isYes ? 'yes' : 'no'} onChange={(e) => setYes(e.target.value === 'yes')}><option value="yes">{t('approve')}</option><option value="no">{t('reject')}</option></select></Field>}
          {isYes && <Field label={t('ben.memberNo')}><input name="memberNo" maxLength={200} defaultValue={deciding.memberNo ?? ''} /></Field>}
          {deciding.state === 'Asked' && <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} required={!isYes} /></Field></div>}
        </FormDialog>
      )}
      {adding && (
        <FormDialog title={t('ben.addMember')} submit={t('save')} onClose={() => setAdding(false)} error={add.error} busy={add.isPending || !person} onSubmit={(form) => add.mutate(form)}>
          <div className="wide"><PersonPicker label={t('employee')} value={person} onChange={setPerson} /></div>
          <Field label={t('ben.plan')}><select name="planId" required defaultValue=""><option value="">{t('choose')}</option>{plans.data?.filter((p) => p.rules.isActive).map((p) => <option key={p.id} value={p.id}>{(language === 'bn' && p.rules.nameBn) || p.rules.name}</option>)}</select></Field>
          <Field label={t('ben.from')}><input name="from" type="month" required defaultValue={thisMonth()} /></Field>
          <div className="wide"><Field label={t('note')}><input name="note" maxLength={200} /></Field></div>
        </FormDialog>
      )}
      {ending && <End member={ending} onClose={() => setEnding(undefined)} />}
    </Card>
  );
}

function Plans({ canEdit }: { canEdit: boolean }) {
  const { t, n, date, language } = useI18n();
  const money = useMoney();
  const plans = useApi<BenefitPlan[]>('/benefits/plans');
  const [editing, setEditing] = useState<{ id?: string; code?: string; rules: Partial<BenefitRules> }>();
  return (
    <Card title={t('ben.plans')} actions={canEdit && <button className="primary" onClick={() => setEditing({ rules: { isActive: true, needsYes: true, kind: 'Health' } })}>{t('ben.addPlan')}</button>}>
      <p className="hint">{t('ben.plansNote')}</p>
      <Loaded query={plans}>{(list) => (
        <div className="scroll"><table>
          <thead><tr><th>{t('name')}</th><th>{t('kind')}</th><th>{t('ben.provider')}</th><th className="num">{t('ben.employeeShare')}</th><th className="num">{t('ben.employerShare')}</th><th className="num">{t('ben.memberCount')}</th><th className="num">{t('ben.companyMonth')}</th><th /></tr></thead>
          <tbody>{list.map((p) => (
            <tr key={p.id}><td><b>{(language === 'bn' && p.rules.nameBn) || p.rules.name}</b><small> · {p.code}</small>{!p.rules.isActive && <> <span className="status">{t('Closed')}</span></>}</td><td>{t(`ben.kind.${p.rules.kind}`)}</td>
              <td>{p.rules.provider ?? '–'}{p.rules.until && <small> · {t('ben.untilDay', { date: date(p.rules.until) })}</small>}</td><td className="num">{money(p.rules.employeeShare)}</td><td className="num">{money(p.rules.employerShare)}</td>
              <td className="num">{n(p.members)}{p.asked > 0 && <> <span className="status wait">+{n(p.asked)}</span></>}</td><td className="num">{money(p.company)}</td>
              <td><button className="link" onClick={() => download(`/benefits/plans/${p.id}/members.xlsx`, `${p.code}.xlsx`)}>{t('excel')}</button>{canEdit && <> <button className="link" onClick={() => setEditing(p)}>{t('edit')}</button></>}</td></tr>
          ))}</tbody>
        </table></div>
      )}</Loaded>
      {editing && <PlanForm plan={editing} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

function PlanForm({ plan, onClose }: { plan: { id?: string; code?: string; rules: Partial<BenefitRules> }; onClose: () => void }) {
  const { t } = useI18n();
  const grades = useApi<Grade[]>('/organization/grades');
  const r = plan.rules;
  const save = useSave((form) => {
    const text = (key: string) => form.get(key) || null;
    const number = (key: string) => Number(form.get(key) || 0);
    const rules = {
      name: text('name'), nameBn: text('nameBn'), kind: text('kind'), provider: text('provider'), policyNo: text('policyNo'), from: text('from'), until: text('until'), about: text('about'), aboutBn: text('aboutBn'),
      cover: form.get('cover') ? number('cover') : null, employeeShare: number('employeeShare'), employerShare: number('employerShare'), perRelative: number('perRelative'), maxRelatives: number('maxRelatives'),
      minServiceMonths: number('minServiceMonths'), minRank: number('minRank'), needsYes: form.has('needsYes'), isActive: form.has('isActive'),
    };
    return plan.id ? api.put(`/benefits/plans/${plan.id}`, rules) : api.post('/benefits/plans', { code: text('code'), rules });
  }, onClose);
  const amount = (key: 'cover' | 'employeeShare' | 'employerShare' | 'perRelative') => <Field label={t(`ben.${key}`)}><input name={key} type="number" min={0} step="0.01" defaultValue={r[key] ?? ''} /></Field>;
  return (
    <FormDialog isWide title={t(plan.id ? 'ben.plan' : 'ben.addPlan')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      {!plan.id && <Field label={t('code')}><input name="code" required maxLength={40} /></Field>}
      <Field label={t('name')}><input name="name" required maxLength={200} defaultValue={r.name} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" maxLength={200} defaultValue={r.nameBn ?? ''} /></Field>
      <Field label={t('kind')}><select name="kind" defaultValue={r.kind}>{kinds.map((k) => <option key={k} value={k}>{t(`ben.kind.${k}`)}</option>)}</select></Field>
      <Field label={t('ben.provider')}><input name="provider" maxLength={200} defaultValue={r.provider ?? ''} /></Field>
      <Field label={t('ben.policyNo')}><input name="policyNo" maxLength={200} defaultValue={r.policyNo ?? ''} /></Field>
      <Field label={t('ben.startsOn')}><input name="from" type="date" defaultValue={r.from ?? ''} /></Field>
      <Field label={t('ben.endsOn')}><input name="until" type="date" defaultValue={r.until ?? ''} /></Field>
      {amount('cover')}{amount('employeeShare')}{amount('employerShare')}{amount('perRelative')}
      <Field label={t('ben.maxRelatives')}><input name="maxRelatives" type="number" min={0} max={20} defaultValue={r.maxRelatives ?? 0} /></Field>
      <Field label={t('ben.minServiceMonths')}><input name="minServiceMonths" type="number" min={0} max={600} defaultValue={r.minServiceMonths ?? 0} /></Field>
      <Field label={t('ben.minRank')}><select key={grades.data ? 'all' : ''} name="minRank" defaultValue={r.minRank ?? 0}><option value={0}>{t('everyGrade')}</option>{[...(grades.data ?? [])].sort((a, b) => a.rank - b.rank).map((g) => <option key={g.id} value={g.rank}>{t('fromGrade', { name: g.name })}</option>)}</select></Field>
      <div className="wide"><Field label={t('ben.about')}><textarea name="about" rows={2} maxLength={1000} defaultValue={r.about ?? ''} /></Field></div>
      <div className="wide"><Field label={t('ben.aboutBn')}><textarea name="aboutBn" rows={2} maxLength={1000} defaultValue={r.aboutBn ?? ''} /></Field></div>
      <Check name="needsYes" on={r.needsYes}>{t('ben.needsYes')}</Check>
      <Check name="isActive" on={r.isActive}>{t('ben.isActive')}</Check>
      <ErrorNote error={grades.error} />
    </FormDialog>
  );
}
