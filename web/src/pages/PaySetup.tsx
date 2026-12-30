import { useState } from 'react';
import {
  api, useApi, type ComponentKind, type ComponentRules, type ExpenseSetup, type ExpenseTypeRules, type Grade, type LineMethod, type LoanProduct, type LoanRules, type PayComponent, type PaySettings,
  type PaySetup, type PayStructure, type RateRules, type StructureLine, type TaxCategory, type TaxRules,
} from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Tabs, today, useMoney, useSave, startTab } from '../ui';
import { BankFormatCard } from './BankFormat';
import { SettlementRulesCard } from './Settlements';

const tabs = ['settings', 'bankFile', 'components', 'structures', 'bands', 'tax', 'loanKinds', 'expenseKinds', 'dailyRates', 'settlement'] as const;
type Named = { name: string; nameBn: string | null; isActive: boolean };

export function PaySetupPage({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const [tab, setTab] = useState(startTab(tabs));
  const pay = useApi<PaySetup>('/payroll/setup');
  const expenses = useApi<ExpenseSetup>('/expenses/setup');
  const loans = useApi<LoanProduct[]>('/loans/products');
  return (
    <Page title={t('paySetup')} note={t('paySetupNote')}>
      <Tabs names={tabs.map((x) => [x, t(`paySetup.${x}`)])} current={tab} onChange={setTab} />
      <Loaded query={pay}>{(s) => (
        <>
          {tab === 'settings' && <Settings key={JSON.stringify(s.settings)} settings={s.settings} canEdit={canEdit} />}
          {tab === 'bankFile' && <BankFormatCard key={JSON.stringify(s.bank)} format={s.bank} canEdit={canEdit} />}
          {tab === 'components' && <Components list={s.components} canEdit={canEdit} />}
          {tab === 'structures' && <Structures setup={s} canEdit={canEdit} />}
          {tab === 'bands' && <Bands key={JSON.stringify(s.bands)} bands={s.bands} canEdit={canEdit} />}
          {tab === 'tax' && <Tax tables={s.taxTables} start={s.settings.taxYearStart} canEdit={canEdit} />}
        </>
      )}</Loaded>
      {tab === 'settlement' && <SettlementRulesCard canEdit={canEdit} />}
      {tab === 'loanKinds' && <Loaded query={loans}>{(list) => <LoanKinds list={list} canEdit={canEdit} />}</Loaded>}
      {tab === 'expenseKinds' && <Loaded query={expenses}>{(s) => <ExpenseKinds setup={s} canEdit={canEdit} />}</Loaded>}
      {tab === 'dailyRates' && <Loaded query={expenses}>{(s) => <Rates list={s.rates} canEdit={canEdit} />}</Loaded>}
    </Page>
  );
}

const number = (form: FormData, key: string) => Number(form.get(key));
const maybe = (form: FormData, key: string) => (form.get(key) ? Number(form.get(key)) : null);

function Settings({ settings: s, canEdit }: { settings: PaySettings; canEdit: boolean }) {
  const { t } = useI18n();
  const save = useSave((form) => api.put('/payroll/settings', {
    ...Object.fromEntries(form), withholdsTax: form.has('withholdsTax'),
    ...Object.fromEntries(numbers.flat().map(([key]) => [key, number(form, key)])), taxYearStart: number(form, 'taxYearStart'),
  }));
  const numbers = [
    [['daysInMonth', 20, 31, 1], ['lateDaysPerAbsence', 0, 31, 1], ['overtimeHours', 100, 400, 0.5], ['overtimeFactor', 1, 5, 0.25]],
    [['fundPercent', 0, 50, 0.5], ['employerFundPercent', 0, 50, 0.5]], [['bigChangePercent', 1, 1000, 1], ['maxDeductionPercent', 1, 100, 1]],
  ] as const;
  const fields = (list: (typeof numbers)[number]) => list.map(([key, min, max, step]) => (
    <Field key={key} label={t(`pay.${key}`)}><input name={key} type="number" min={min} max={max} step={step} required disabled={!canEdit} defaultValue={s[key]} /></Field>
  ));
  const base = (key: 'absenceBase' | 'leavePayBase') => (
    <Field label={t(`pay.${key}`)}><select name={key} disabled={!canEdit} defaultValue={s[key]}><option value="Basic">{t('basicSalary')}</option><option value="Gross">{t('grossSalary')}</option></select></Field>
  );
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card title={t('payTime')}><div className="form">{fields(numbers[0])}{base('absenceBase')}{base('leavePayBase')}</div><p className="hint">{t('payTimeNote')}</p></Card>
      <Card title={t('fundAndTax')}>
        <div className="form">
          {fields(numbers[1])}
          <Field label={t('pay.taxYearStart')}><input name="taxYearStart" type="number" min={1} max={12} required disabled={!canEdit} defaultValue={s.taxYearStart} /></Field>
          <Check name="withholdsTax" on={s.withholdsTax} disabled={!canEdit}>{t('pay.withholdsTax')}</Check>
        </div>
      </Card>
      <Card title={t('payChecks')}><div className="form">{fields(numbers[2])}</div></Card>
      <Card title={t('accounts2')}>
        <div className="form">
          <Field label={t('currencyCode')}><input name="currency" required minLength={3} maxLength={3} disabled={!canEdit} defaultValue={s.currency} /></Field>
          <Field label={t('pay.netAccount')}><input name="netAccount" maxLength={200} disabled={!canEdit} defaultValue={s.netAccount ?? ''} /></Field>
          <Field label={t('pay.companyBankAccount')}><input name="companyBankAccount" maxLength={200} disabled={!canEdit} defaultValue={s.companyBankAccount ?? ''} /></Field>
        </div>
        <ErrorNote error={save.error} />
        {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
      </Card>
    </form>
  );
}

/** Code and both names, which every list here has. */
export function Names({ code, names }: { code?: string; names: Partial<Named> }) {
  const { t } = useI18n();
  return (
    <>
      <Field label={t('code')}><input name="code" required maxLength={40} disabled={code !== undefined} defaultValue={code} /></Field>
      {code === undefined ? <span /> : <Check name="isClosed" on={!names.isActive}>{t('notUsed')}</Check>}
      <Field label={t('nameEn')}><input name="name" required maxLength={200} defaultValue={names.name} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" lang="bn" maxLength={200} defaultValue={names.nameBn ?? ''} /></Field>
    </>
  );
}
export const namesOf = (form: FormData) => ({ name: form.get('name'), nameBn: form.get('nameBn'), isActive: !form.has('isClosed') });

/** Sends rules to a list whose entries are added with a code and changed by id. */
export const store = (path: string, id: string | undefined, code: unknown, rules: object) => (id ? api.put(`${path}/${id}`, rules) : api.post(path, { code, rules }));

export type Editing<T> = { id?: string; code?: string; rules: Partial<T> };

function Components({ list, canEdit }: { list: PayComponent[]; canEdit: boolean }) {
  const { t } = useI18n();
  const [editing, setEditing] = useState<Editing<ComponentRules> & { use?: PayComponent['use'] }>();
  const [kind, setKind] = useState<ComponentKind>('Earning');
  const open = (item: NonNullable<typeof editing>) => { setEditing(item); setKind(item.rules.kind ?? 'Earning'); };
  const save = useSave((form) => store('/payroll/components', editing!.id, form.get('code'), {
    ...namesOf(form), kind, isTaxable: form.has('isTaxable'), account: form.get('account'), creditAccount: kind === 'EmployerCost' ? form.get('creditAccount') : null,
  }), () => setEditing(undefined));
  const isFixed = editing?.use !== undefined && editing.use !== 'None';
  return (
    <Card title={t('paySetup.components')} actions={canEdit && <button onClick={() => open({ rules: { isActive: true, isTaxable: true } })}>{t('addComponent')}</button>}>
      <p className="hint">{t('componentsNote')}</p>
      <div className="scroll">
        <table>
          <thead><tr><th>{t('name')}</th><th>{t('kind')}</th><th>{t('usedFor')}</th><th>{t('taxable')}</th><th>{t('glAccount')}</th><th /></tr></thead>
          <tbody>
            {list.map((c) => (
              <tr key={c.id}>
                <td>{c.name}<br /><small>{c.code}</small></td><td>{t(`kind.${c.rules.kind}`)}</td><td>{c.use === 'None' ? '–' : t(`use.${c.use}`)}</td><td>{t(c.rules.isTaxable ? 'yes' : 'no')}</td>
                <td>{[c.rules.account, c.rules.creditAccount].filter(Boolean).join(' / ') || '–'}</td>
                <td className="row-actions">{!c.rules.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => open(c)}>{t('edit')}</button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {editing && (
        <FormDialog title={t(editing.id ? 'component' : 'addComponent')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={editing.rules} />
          <Field label={t('kind')}><select value={kind} disabled={isFixed} onChange={(e) => setKind(e.target.value as ComponentKind)}>{(['Earning', 'Deduction', 'EmployerCost'] as const).map((k) => <option key={k} value={k}>{t(`kind.${k}`)}</option>)}</select></Field>
          <Field label={t('glAccount')}><input name="account" maxLength={200} defaultValue={editing.rules.account ?? ''} /></Field>
          {kind === 'EmployerCost' && <Field label={t('creditAccount')}><input name="creditAccount" maxLength={200} defaultValue={editing.rules.creditAccount ?? ''} /></Field>}
          <Check name="isTaxable" on={editing.rules.isTaxable}>{t(kind === 'Deduction' ? 'lowersTax' : 'taxable')}</Check>
          {isFixed && <p className="wide hint">{t('fixedComponent')}</p>}
        </FormDialog>
      )}
    </Card>
  );
}

function Structures({ setup, canEdit }: { setup: PaySetup; canEdit: boolean }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const [editing, setEditing] = useState<Partial<PayStructure>>();
  const [lines, setLines] = useState<StructureLine[]>([]);
  const usable = setup.components.filter((c) => c.rules.kind === 'Earning' && (c.use === 'None' || c.use === 'Basic'));
  const nameOf = (id: string) => setup.components.find((c) => c.id === id)?.name;
  const open = (s: Partial<PayStructure>) => { setEditing(s); setLines(s.lines ?? usable.filter((c) => c.use === 'Basic').map((c) => ({ componentId: c.id, method: 'PercentOfGross', value: 50 }))); };
  const save = useSave((form) => {
    const body = { ...namesOf(form), code: form.get('code'), lines };
    return editing!.id ? api.put(`/payroll/structures/${editing!.id}`, body) : api.post('/payroll/structures', body);
  }, () => setEditing(undefined));
  const set = (index: number, part: Partial<StructureLine>) => setLines(lines.map((l, i) => (i === index ? { ...l, ...part } : l)));
  return (
    <Card title={t('paySetup.structures')} actions={canEdit && <button onClick={() => open({})}>{t('addStructure')}</button>}>
      <p className="hint">{t('structuresNote')}</p>
      <ul className="requests">
        {setup.structures.map((s) => (
          <li key={s.id}><b>{s.name}</b><span>{s.code}</span>
            <span>{s.lines.map((l) => `${nameOf(l.componentId)}: ${l.method === 'Rest' ? t('method.Rest') : l.method === 'Fixed' ? money(l.value) : t(`methodOf.${l.method}`, { n: n(l.value) })}`).join(' · ')}</span>
            {!s.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => open(s)}>{t('edit')}</button>}</li>
        ))}
      </ul>
      {editing && (
        <FormDialog title={t(editing.id ? 'structure' : 'addStructure')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={{ name: editing.nameEn, nameBn: editing.nameBn, isActive: editing.isActive ?? true }} />
          <div className="wide">
            {lines.map((l, i) => (
              <div key={i} className="contact">
                <select aria-label={t('component')} required value={l.componentId} onChange={(e) => set(i, { componentId: e.target.value })}><option value="">{t('choose')}</option>{usable.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select>
                <select aria-label={t('howMuch')} value={l.method} onChange={(e) => set(i, { method: e.target.value as LineMethod })}>{(['PercentOfGross', 'PercentOfBasic', 'Fixed', 'Rest'] as const).map((m) => <option key={m} value={m}>{t(`method.${m}`)}</option>)}</select>
                {l.method === 'Rest' ? <span /> : <input aria-label={t('value')} type="number" min={0} step="0.01" required value={l.value} onChange={(e) => set(i, { value: Number(e.target.value) })} />}
                <button type="button" className="link" onClick={() => setLines(lines.filter((_, k) => k !== i))}>{t('remove')}</button>
              </div>
            ))}
            <button type="button" className="link" onClick={() => setLines([...lines, { componentId: '', method: lines.some((l) => l.method === 'Rest') ? 'Fixed' : 'Rest', value: 0 }])}>{t('addLine')}</button>
          </div>
        </FormDialog>
      )}
    </Card>
  );
}

function Bands({ bands, canEdit }: { bands: PaySetup['bands']; canEdit: boolean }) {
  const { t } = useI18n();
  const grades = useApi<Grade[]>('/organization/grades');
  const save = useSave((form) => api.put('/payroll/bands', (grades.data ?? []).filter((g) => form.get(`low-${g.id}`) && form.get(`high-${g.id}`))
    .map((g) => ({ gradeId: g.id, lowest: number(form, `low-${g.id}`), highest: number(form, `high-${g.id}`) }))));
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card title={t('paySetup.bands')}>
        <p className="hint">{t('bandsNote')}</p>
        <Loaded query={grades}>{(list) => (
          <table>
            <thead><tr><th>{t('grade')}</th><th>{t('lowest')}</th><th>{t('highest')}</th></tr></thead>
            <tbody>
              {list.map((g) => {
                const band = bands.find((b) => b.gradeId === g.id);
                return <tr key={g.id}><td>{g.name}<br /><small>{g.code}</small></td>{(['low', 'high'] as const).map((k) => (
                  <td key={k}><input name={`${k}-${g.id}`} aria-label={`${g.name}: ${t(k === 'low' ? 'lowest' : 'highest')}`} type="number" min={0} step="0.01" disabled={!canEdit} defaultValue={band?.[k === 'low' ? 'lowest' : 'highest'] ?? ''} /></td>
                ))}</tr>;
              })}
            </tbody>
          </table>
        )}</Loaded>
        <ErrorNote error={save.error} />
        {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
      </Card>
    </form>
  );
}

const categories: TaxCategory[] = ['General', 'WomanOrSenior', 'DisabledOrThirdGender', 'FreedomFighter'];

function Tax({ tables, start, canEdit }: { tables: PaySetup['taxTables']; start: number; canEdit: boolean }) {
  const { t } = useI18n();
  const [year, setYear] = useState(tables[0]?.year);
  const yearNow = Number(today().slice(0, 4)) - (Number(today().slice(5, 7)) < start ? 1 : 0);
  const next = (tables[0]?.year ?? yearNow - 1) + 1;
  const isNew = !tables.some((x) => x.year === year);
  const rules = (tables.find((x) => x.year === year) ?? tables[0])?.rules;
  const span = (y: number) => `${y}–${y + 1}`;
  return (
    <Card title={t('paySetup.tax')} actions={<>
      <select className="year" aria-label={t('taxYear')} value={year} onChange={(e) => setYear(Number(e.target.value))}>{isNew && <option value={year}>{span(year)}</option>}{tables.map((x) => <option key={x.year} value={x.year}>{span(x.year)}</option>)}</select>
      {canEdit && !isNew && <button onClick={() => setYear(next)}>{t('addTaxYear', { year: span(next) })}</button>}
    </>}>
      <p className="notice">{t('taxCheckNote')}</p>
      {isNew && <p className="hint">{t('taxCopied', { year: span(tables[0].year) })}</p>}
      {rules && <TaxForm key={`${year}${JSON.stringify(rules)}`} year={year} rules={rules} canEdit={canEdit} />}
    </Card>
  );
}

function TaxForm({ year, rules, canEdit }: { year: number; rules: TaxRules; canEdit: boolean }) {
  const { t } = useI18n();
  const [bands, setBands] = useState(rules.bands);
  const keys = ['extraForDisabledChild', 'exemptDivisor', 'exemptCap', 'minimumTax', 'rebateIncomePercent', 'rebateInvestmentPercent', 'rebateCap', 'nonResidentPercent'] as const;
  const save = useSave((form) => api.put(`/payroll/tax/${year}`, {
    ...Object.fromEntries(keys.map((k) => [k, number(form, k)])), freeAmounts: Object.fromEntries(categories.map((c) => [c, number(form, `free-${c}`)])), bands,
  }));
  const set = (index: number, part: Partial<TaxRules['bands'][number]>) => setBands(bands.map((b, i) => (i === index ? { ...b, ...part } : b)));
  const input = { type: 'number', min: 0, step: 'any', required: true, disabled: !canEdit } as const;
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <h3>{t('taxFreeAmounts')}</h3>
      <div className="form">
        {categories.map((c) => <Field key={c} label={t(`tax.${c}`)}><input {...input} name={`free-${c}`} defaultValue={rules.freeAmounts[c] ?? rules.freeAmounts.General} /></Field>)}
        <Field label={t('taxRule.extraForDisabledChild')}><input {...input} name="extraForDisabledChild" defaultValue={rules.extraForDisabledChild} /></Field>
      </div>
      <h3>{t('taxBands')}</h3>
      {bands.map((b, i) => (
        <div key={i} className="criterion band">
          {b.width === null ? <span>{t('allTheRest')}</span> : <Field label={t('nextAmount')}><input {...input} min={1} value={b.width} onChange={(e) => set(i, { width: Number(e.target.value) })} /></Field>}
          <Field label={t('taxPercent')}><input {...input} max={100} className="number" value={b.percent} onChange={(e) => set(i, { percent: Number(e.target.value) })} /></Field>
          {canEdit && b.width !== null ? <button type="button" className="link" onClick={() => setBands(bands.filter((_, k) => k !== i))}>{t('remove')}</button> : <span />}
        </div>
      ))}
      {canEdit && <button type="button" className="link" onClick={() => setBands([...bands.slice(0, -1), { width: 100000, percent: 0 }, bands.at(-1)!])}>{t('addBand')}</button>}
      <h3>{t('taxOther')}</h3>
      <div className="form">{keys.slice(1).map((k) => <Field key={k} label={t(`taxRule.${k}`)}><input {...input} name={k} defaultValue={rules[k]} /></Field>)}</div>
      <ErrorNote error={save.error} />
      {canEdit && <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>}
    </form>
  );
}

function LoanKinds({ list, canEdit }: { list: LoanProduct[]; canEdit: boolean }) {
  const { t, n } = useI18n();
  const money = useMoney();
  const [editing, setEditing] = useState<Editing<LoanRules>>();
  const save = useSave((form) => store('/loans/products', editing!.id, form.get('code'), {
    ...namesOf(form), maxTimesGross: number(form, 'maxTimesGross'), maxAmount: maybe(form, 'maxAmount'), maxInstallments: number(form, 'maxInstallments'), minServiceMonths: number(form, 'minServiceMonths'),
    interestPercent: number(form, 'interestPercent'), oneAtATime: form.has('oneAtATime'), interestBack: form.has('interestBack'),
  }), () => setEditing(undefined));
  const r = editing?.rules ?? {};
  return (
    <Card title={t('paySetup.loanKinds')} actions={canEdit && <button onClick={() => setEditing({ rules: { isActive: true, oneAtATime: true } })}>{t('addLoanKind')}</button>}>
      <ul className="requests">
        {list.map((p) => (
          <li key={p.id}><b>{p.name}</b><span>{p.code}</span><span>{[
            p.rules.maxTimesGross > 0 && t('atMostTimes', { n: n(p.rules.maxTimesGross) }), p.rules.maxAmount !== null && t('atMostAmount', { amount: money(p.rules.maxAmount) }), t('atMostMonths', { n: p.rules.maxInstallments }),
            p.rules.minServiceMonths > 0 && t('afterMonthsOf', { n: p.rules.minServiceMonths }), p.rules.interestPercent > 0 && t('interestOf', { n: n(p.rules.interestPercent) }),
          ].filter(Boolean).join(' · ')}</span>{!p.rules.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => setEditing(p)}>{t('edit')}</button>}</li>
        ))}
      </ul>
      {editing && (
        <FormDialog title={t(editing.id ? 'loanKind' : 'addLoanKind')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={r} />
          <Field label={t('maxTimesGross')}><input name="maxTimesGross" type="number" min={0} max={100} step="0.1" required defaultValue={r.maxTimesGross ?? 1} /></Field>
          <Field label={t('maxAmount')}><input name="maxAmount" type="number" min={1} step="0.01" defaultValue={r.maxAmount ?? ''} /></Field>
          <Field label={t('maxInstallments')}><input name="maxInstallments" type="number" min={1} max={120} required defaultValue={r.maxInstallments ?? 12} /></Field>
          <Field label={t('minServiceMonths')}><input name="minServiceMonths" type="number" min={0} max={240} required defaultValue={r.minServiceMonths ?? 0} /></Field>
          <Field label={t('interestPercent')}><input name="interestPercent" type="number" min={0} max={50} step="0.01" required defaultValue={r.interestPercent ?? 0} /></Field>
          <Check name="oneAtATime" on={r.oneAtATime}>{t('oneAtATime')}</Check>
          <Check name="interestBack" on={r.interestBack}>{t('interestBack')}</Check>
          <p className="wide hint">{t('loanKindNote')}</p>
        </FormDialog>
      )}
    </Card>
  );
}

function ExpenseKinds({ setup, canEdit }: { setup: ExpenseSetup; canEdit: boolean }) {
  const { t } = useI18n();
  const money = useMoney();
  const [editing, setEditing] = useState<Editing<ExpenseTypeRules>>();
  const save = useSave((form) => store('/expenses/types', editing!.id, form.get('code'), {
    ...namesOf(form), maxAmount: maybe(form, 'maxAmount'), receiptAbove: maybe(form, 'receiptAbove'), perKilometre: maybe(form, 'perKilometre'), account: form.get('account'),
  }), () => setEditing(undefined));
  const keep = useSave((form) => api.put('/expenses/settings', { ...Object.fromEntries(form), maxAgeDays: number(form, 'maxAgeDays') }));
  const r = editing?.rules ?? {};
  return (
    <>
      <Card title={t('paySetup.expenseKinds')} actions={canEdit && <button onClick={() => setEditing({ rules: { isActive: true } })}>{t('addExpenseKind')}</button>}>
        <p className="hint">{t('expenseKindsNote')}</p>
        <div className="scroll">
          <table>
            <thead><tr><th>{t('name')}</th><th className="num">{t('maxAmount')}</th><th className="num">{t('receiptAbove')}</th><th>{t('glAccount')}</th><th /></tr></thead>
            <tbody>
              {setup.types.map((x) => (
                <tr key={x.id}><td>{x.name}<br /><small>{x.code}{x.rules.perKilometre && ` · ${t('perKilometreOf', { amount: money(x.rules.perKilometre) })}`}</small></td><td className="num">{x.rules.maxAmount === null ? t('noLimit') : money(x.rules.maxAmount)}</td><td className="num">{x.rules.receiptAbove === null ? '–' : money(x.rules.receiptAbove)}</td><td>{x.rules.account ?? '–'}</td>
                  <td className="row-actions">{!x.rules.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => setEditing(x)}>{t('edit')}</button>}</td></tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      <form key={JSON.stringify(setup.settings)} onSubmit={(e) => { e.preventDefault(); keep.mutate(new FormData(e.currentTarget)); }}>
        <Card title={t('settings')}>
          <div className="form">
            <Field label={t('maxAgeDays')}><input name="maxAgeDays" type="number" min={1} max={1000} required disabled={!canEdit} defaultValue={setup.settings.maxAgeDays} /></Field>
            {(['allowanceAccount', 'advanceAccount', 'payableAccount', 'cardAccount'] as const).map((k) => <Field key={k} label={t(k)}><input name={k} maxLength={200} disabled={!canEdit} defaultValue={setup.settings[k] ?? ''} /></Field>)}
          </div>
          <ErrorNote error={keep.error} />
          {canEdit && <div className="actions end"><button className="primary" disabled={keep.isPending}>{t('save')}</button></div>}
        </Card>
      </form>
      {editing && (
        <FormDialog title={t(editing.id ? 'expenseKind' : 'addExpenseKind')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={r} />
          <Field label={t('maxAmount')}><input name="maxAmount" type="number" min={1} step="0.01" defaultValue={r.maxAmount ?? ''} /></Field>
          <Field label={t('receiptAbove')}><input name="receiptAbove" type="number" min={0} step="0.01" defaultValue={r.receiptAbove ?? ''} /></Field>
          <Field label={t('perKilometre')}><input name="perKilometre" type="number" min={0.01} step="0.01" defaultValue={r.perKilometre ?? ''} /></Field>
          <Field label={t('glAccount')}><input name="account" maxLength={200} defaultValue={r.account ?? ''} /></Field>
        </FormDialog>
      )}
    </>
  );
}

function Rates({ list, canEdit }: { list: ExpenseSetup['rates']; canEdit: boolean }) {
  const { t } = useI18n();
  const money = useMoney();
  const grades = useApi<Grade[]>('/organization/grades');
  const [editing, setEditing] = useState<Editing<RateRules>>();
  const [levels, setLevels] = useState<RateRules['levels']>([]);
  const open = (x: Editing<RateRules>) => { setEditing(x); setLevels(x.rules.levels ?? [{ fromRank: 0, perDay: 0 }]); };
  const save = useSave((form) => store('/expenses/rates', editing!.id, form.get('code'), { ...namesOf(form), levels }), () => setEditing(undefined));
  const set = (index: number, part: Partial<RateRules['levels'][number]>) => setLevels(levels.map((l, i) => (i === index ? { ...l, ...part } : l)));
  const nameOf = (rank: number) => grades.data?.find((g) => g.rank === rank)?.name ?? (rank === 0 ? t('everyGrade') : String(rank));
  return (
    <Card title={t('paySetup.dailyRates')} actions={canEdit && <button onClick={() => open({ rules: { isActive: true } })}>{t('addRate')}</button>}>
      <p className="hint">{t('ratesNote')}</p>
      <ul className="requests">
        {list.map((x) => <li key={x.id}><b>{x.name}</b><span>{x.code}</span><span>{x.rules.levels.map((l) => `${t('fromGrade', { name: nameOf(l.fromRank) })}: ${money(l.perDay)}`).join(' · ')}</span>
          {!x.rules.isActive && <span className="status">{t('Closed')}</span>}{canEdit && <button className="link" onClick={() => open(x)}>{t('edit')}</button>}</li>)}
      </ul>
      {editing && (
        <FormDialog title={t(editing.id ? 'dailyAllowance' : 'addRate')} submit={t('save')} onClose={() => setEditing(undefined)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          <Names code={editing.code} names={editing.rules} />
          <div className="wide">
            {levels.map((l, i) => (
              <div key={i} className="criterion">
                <select aria-label={t('grade')} value={l.fromRank} onChange={(e) => set(i, { fromRank: Number(e.target.value) })}>
                  {!grades.data?.some((g) => g.rank === l.fromRank) && <option value={l.fromRank}>{nameOf(l.fromRank)}</option>}{grades.data?.map((g) => <option key={g.id} value={g.rank}>{t('fromGrade', { name: g.name })}</option>)}
                </select>
                <input className="number" aria-label={t('perDay')} type="number" min={0} step="0.01" required value={l.perDay} onChange={(e) => set(i, { perDay: Number(e.target.value) })} />
                {levels.length > 1 ? <button type="button" className="link" onClick={() => setLevels(levels.filter((_, k) => k !== i))}>{t('remove')}</button> : <span />}
              </div>
            ))}
            <button type="button" className="link" onClick={() => setLevels([...levels, { fromRank: (grades.data ?? []).map((g) => g.rank).find((x) => !levels.some((l) => l.fromRank === x)) ?? 0, perDay: 0 }])}>{t('addLevel')}</button>
          </div>
        </FormDialog>
      )}
    </Card>
  );
}
