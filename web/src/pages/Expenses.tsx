import { useQuery } from '@tanstack/react-query';
import { useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, download, useApi, type CardCharge, type ClaimLine, type ClaimPayload, type ClaimRow, type ExpenseSetup, type Me, type TripLeg, type TripRow } from '../api';
import { useI18n } from '../i18n';
import { ImportExcel } from '../importing';
import { MoreFolded, readMore, useMoreFacts, type More } from '../more';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, PersonPicker, Status, Tabs, newId, today, useDelayed, useMessage, useMoney, useSave, useSend, type Choice } from '../ui';
import { useDays } from './Leave';

type Tab = 'claims' | 'trips' | 'allClaims' | 'allTrips' | 'cards';

export function Expenses({ me }: { me: Me }) {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const sees = me.roles.some((r) => r === 'Payroll' || r === 'HrHead');
  const names = [...(me.employmentId ? ['claims', 'trips'] : []), ...(sees ? ['allClaims', 'allTrips', 'cards'] : [])] as Tab[];
  const tab = names.find((x) => x === params.get('tab')) ?? names[0];
  const edit = params.get('edit') ?? undefined; // a request that was sent back
  const all = tab === 'allClaims' || tab === 'allTrips';
  const props = { all, me, edit, onEdited: () => setParams({ tab }, { replace: true }) };
  return (
    <Page title={t('expenses')} note={t('expensesNote')}>
      <Tabs names={names.map((x) => [x, t(`expenses.${x}`)])} current={tab} onChange={(next) => setParams({ tab: next }, { replace: true })} />
      {tab === 'cards' ? <Cards canEdit={me.roles.includes('Payroll')} /> : tab === 'claims' || tab === 'allClaims' ? <Claims key={tab} {...props} /> : <Trips key={tab} {...props} />}
    </Page>
  );
}

type ListProps = { all: boolean; me: Me; edit?: string; onEdited: () => void };

function Claims({ all, me, edit, onEdited }: ListProps) {
  const { t, date, month } = useI18n();
  const money = useMoney();
  const claims = useApi<ClaimRow[]>(`/expenses/claims?all=${all}`);
  const [asking, setAsking] = useState(false);
  const [open, setOpen] = useState<ClaimRow>();
  const [paying, setPaying] = useState<ClaimRow>();
  const [filing, setFiling] = useState(false);
  const canPay = all && me.roles.includes('Payroll');
  const pay = useSave((form) => api.post(`/expenses/claims/${paying!.id}/pay`, { on: form.get('on') }), () => setPaying(undefined));
  const returned = claims.data?.find((c) => c.id === edit);
  return (
    <Card title={t(all ? 'expenses.allClaims' : 'expenses.claims')} actions={<>
      {all && <button onClick={() => setFiling(true)}>{t('journalFile')}</button>}
      {(!all || canPay) && <button className="primary" onClick={() => setAsking(true)}>{t('askClaim')}</button>}
    </>}>
      <Loaded query={claims}>{(list) => list.length === 0 ? <p className="empty">{t('noClaims')}</p> : (
        <div className="scroll">
          <table>
            <thead><tr>{all && <th>{t('employee')}</th>}<th>{t('whatFor')}</th><th className="num">{t('total')}</th><th className="num">{t('payable')}</th><th>{t('state')}</th><th>{t('payment')}</th><th /></tr></thead>
            <tbody>
              {list.map((c) => {
                const waits = c.status === 'Approved' && c.payable !== 0 && !c.paidOn && !c.paidMonth;
                return (
                  <tr key={c.id}>
                    {all && <td>{c.employee}</td>}<td><button className="link" onClick={() => setOpen(c)}>{c.title}</button></td><td className="num">{money(c.total)}</td><td className="num"><b>{money(c.payable)}</b></td>
                    <td><Status value={c.status} /></td><td>{c.paidOn ? date(c.paidOn) : c.paidMonth ? t('withSalaryOf', { month: month(c.paidMonth) }) : waits ? t('withNextSalary') : '–'}</td>
                    <td className="row-actions">{canPay && waits && c.employmentId !== me.employmentId && <button className="link" onClick={() => setPaying(c)}>{t('payNow')}</button>}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}</Loaded>
      {(asking || returned) && <ClaimDialog key={returned?.id} start={returned} forOthers={all && !returned} onClose={() => { setAsking(false); if (edit) onEdited(); }} />}
      {open && <FormDialog title={open.title} onClose={() => setOpen(undefined)} onSubmit={() => {}} error={null} busy={false}><div className="wide"><ClaimView claim={open} /></div></FormDialog>}
      {paying && (
        <FormDialog title={t('payNow')} submit={t('markPaid')} onClose={() => setPaying(undefined)} error={pay.error} busy={pay.isPending} onSubmit={(form) => pay.mutate(form)}>
          <p className="wide">{t('payNowNote', { name: paying.employee ?? '', amount: money(paying.payable) })}</p>
          <Field label={t('paidOn')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field>
        </FormDialog>
      )}
      {filing && <JournalDialog onClose={() => setFiling(false)} />}
    </Card>
  );
}

/** The statements of the company cards, and which payment has its claim. */
function Cards({ canEdit }: { canEdit: boolean }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const cards = useApi<CardCharge[]>('/expenses/cards?all=true');
  const [importing, setImporting] = useState(false);
  const [onlyOpen, setOnlyOpen] = useState(true);
  const remove = useSend((id: string) => api.remove(`/expenses/cards/${id}`));
  return (
    <Card title={t('expenses.cards')} actions={canEdit && <button className="primary" onClick={() => setImporting(true)}>{t('addStatement')}</button>}>
      <p className="hint">{t('cardsNote')}</p>
      <label className="check"><input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} />{t('onlyUnclaimed')}</label>
      <ErrorNote error={remove.error} />
      <Loaded query={cards}>{(all) => {
        const list = all.filter((c) => !onlyOpen || !c.claimId);
        return list.length === 0 ? <p className="empty">{t('noCards')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr><th>{t('date')}</th><th>{t('employee')}</th><th>{t('lineMore.seller')}</th><th>{t('cardReference')}</th><th className="num">{t('amount')}</th><th>{t('claim')}</th><th /></tr></thead>
              <tbody>{list.map((c) => (
                <tr key={c.id}><td>{date(c.on)}</td><td>{c.employee}</td><td>{c.seller}</td><td>{c.reference}</td><td className="num">{money(c.amount)}</td><td>{c.claim ?? <span className="status wait">{t('notClaimed')}</span>}</td>
                  <td className="row-actions">{canEdit && !c.claimId && <button className="link" disabled={remove.isPending} onClick={() => remove.mutate(c.id)}>{t('remove')}</button>}</td></tr>
              ))}</tbody>
            </table>
          </div>
        );
      }}</Loaded>
      {importing && <ImportExcel path="/expenses/cards" note={t('statementNote')} onClose={() => setImporting(false)} />}
    </Card>
  );
}

function JournalDialog({ onClose }: { onClose: () => void }) {
  const { t } = useI18n();
  const get = useSend((form: FormData) => download(`/expenses/journal.xlsx?from=${form.get('from')}&to=${form.get('to')}`, `expenses-${form.get('from')}.xlsx`), onClose);
  return (
    <FormDialog title={t('journalFile')} submit={t('excel')} onClose={onClose} error={get.error} busy={get.isPending} onSubmit={(form) => get.mutate(form)}>
      <Field label={t('from')}><input name="from" type="date" required defaultValue={today().slice(0, 8) + '01'} /></Field>
      <Field label={t('to')}><input name="to" type="date" required defaultValue={today()} /></Field>
    </FormDialog>
  );
}

function ClaimView({ claim }: { claim: ClaimRow }) {
  const { t } = useI18n();
  const setup = useApi<ExpenseSetup>('/expenses/setup');
  const trips = useApi<TripRow[]>('/trips', !!claim.tripId);
  const nameOf = (id: string) => setup.data?.types.find((x) => x.id === id)?.name ?? t('expenseKind');
  return <ClaimSums claim={{ ...claim, trip: trips.data?.find((x) => x.id === claim.tripId)?.purpose ?? null, findings: [], lines: claim.lines.map((l) => ({ ...l, amount: l.amount!, type: nameOf(l.typeId), typeBn: null, isOnCard: !!l.chargeId })) }} />;
}

/** The lines of a claim, for its owner and for the approver. */
export function ClaimSums({ claim: c }: { claim: Omit<ClaimPayload, 'currency' | 'title'> }) {
  const { t, n, date, language } = useI18n();
  const money = useMoney();
  const days = useDays();
  const more = useMoreFacts();
  const about = (line: number) => c.findings.filter((f) => f.line === line);
  return (
    <>
      {c.trip && <p>{t('trip')}: <b>{c.trip.replace(/\d{4}-\d\d-\d\d/g, date)}</b></p>}
      <div className="scroll">
        <table>
          <thead><tr><th>{t('date')}</th><th>{t('expenseKind')}</th><th>{t('note')}</th><th className="num">{t('amount')}</th><th>{t('receipt')}</th></tr></thead>
          <tbody>
            {c.lines.map((l, i) => (
              <tr key={i}>
                <td>{date(l.date)}</td><td>{(language === 'bn' && l.typeBn) || l.type}</td>
                <td>{l.isOnCard && <span className="chips"><span className="status">{t(l.isPrivate ? 'privateOnCard' : 'onCard')}</span></span>}{l.note}{more('lineMore', l.more).map(([name, value]) => <small key={name} className="line-more">{name}: {value}</small>)}<span className="chips">{about(i + 1).map((f) => <span key={f.code} className="status wait">{t(`finding.${f.code}`)}{f.detail && `: ${money(Number(f.detail))}`}</span>)}</span></td>
                <td className="num">{money(l.amount)}{l.currency && <><br /><small>{l.currency} {n(l.foreign!)} × {n(l.rate!)}</small></>}</td>
                <td>{l.receiptId ? <button type="button" className="link" onClick={() => download(`/expenses/receipts/${l.receiptId}`, `receipt-${i + 1}`)}>{t('openFile')}</button> : '–'}</td>
              </tr>
            ))}
            {c.allowance > 0 && <tr><td /><td>{t('dailyAllowance')}</td><td>{days(c.allowanceDays)}</td><td className="num">{money(c.allowance)}</td><td /></tr>}
          </tbody>
        </table>
      </div>
      <Facts items={[[t('total'), money(c.total)], [t('advanceTaken'), c.advance > 0 && money(c.advance)], [t('onCard'), !!c.onCard && money(c.onCard)], [t(c.payable < 0 ? 'owesBack' : 'payable'), <b>{money(Math.abs(c.payable))}</b>]]} />
    </>
  );
}

const emptyLine = (): Line => ({ key: newId(), date: today(), typeId: '', amount: '', note: '', receiptId: null, currency: '', foreign: '', rate: '', more: {}, chargeId: null, isPrivate: false });
type Line = { key: string; date: string; typeId: string; amount: string; note: string; receiptId: string | null; currency: string; foreign: string; rate: string; more: More; chargeId: string | null; isPrivate: boolean };
const toText = (l: ClaimLine): Line => ({
  key: newId(), date: l.date, typeId: l.typeId, amount: String(l.amount ?? ''), note: l.note ?? '', receiptId: l.receiptId, currency: l.currency ?? '', foreign: String(l.foreign ?? ''), rate: String(l.rate ?? ''), more: l.more ?? {}, chargeId: l.chargeId ?? null, isPrivate: l.isPrivate ?? false,
});
const toBody = (l: Line): ClaimLine => ({
  date: l.date, typeId: l.typeId, amount: l.currency ? null : Number(l.amount), note: l.note || null, receiptId: l.receiptId, currency: l.currency || null,
  foreign: l.currency ? Number(l.foreign) : null, rate: l.currency ? Number(l.rate) : null, more: l.more, chargeId: l.chargeId, isPrivate: l.isPrivate,
});

function ClaimDialog({ start, forOthers, onClose }: { start?: ClaimRow; forOthers: boolean; onClose: () => void }) {
  const { t, date } = useI18n();
  const money = useMoney();
  const message = useMessage();
  const setup = useApi<ExpenseSetup>('/expenses/setup');
  const trips = useApi<TripRow[]>(`/trips?all=${forOthers}`);
  const cards = useApi<CardCharge[]>(`/expenses/cards?all=${forOthers}`);
  const [person, setPerson] = useState<Choice | null>(null);
  const [title, setTitle] = useState(start?.title ?? '');
  const [tripId, setTrip] = useState(start?.tripId ?? '');
  const [days, setDays] = useState(String(start?.allowanceDays ?? 0));
  const [lines, setLines] = useState<Line[]>(start?.lines.map(toText) ?? [emptyLine()]);
  // An answer about one receipt can arrive while another line is being typed.
  const set = (index: number, part: Partial<Line> | ((line: Line) => Partial<Line>)) =>
    setLines((all) => all.map((l, i) => (i === index ? { ...l, ...(typeof part === 'function' ? part(l) : part) } : l)));
  const usable = trips.data?.filter((x) => x.id === start?.tripId || (x.status === 'Approved' && !x.isClaimed && (!forOthers || x.employmentId === person?.id))) ?? [];
  const charges = cards.data?.filter((c) => (!c.claimId || c.claimId === start?.id) && (!forOthers || c.employmentId === person?.id) && !lines.some((l) => l.chargeId === c.id)) ?? [];
  const byDistance = (typeId: string) => setup.data?.types.find((x) => x.id === typeId)?.rules.perKilometre;
  const trip = usable.find((x) => x.id === tripId);
  const body = { employmentId: person?.id ?? null, title, tripId: tripId || null, allowanceDays: tripId ? Number(days) : 0, lines: lines.map(toBody) };
  const isFull = !!title && (lines.length > 0 || body.allowanceDays > 0) && body.lines.every((l) => l.typeId && l.date && (l.currency ? l.foreign! > 0 && l.rate! > 0 : !l.chargeId && byDistance(l.typeId) ? Number(l.more?.kilometres) > 0 : l.amount! > 0)) && (!forOthers || !!person);
  const asked = useDelayed(isFull ? JSON.stringify(body) : '');
  const send = useSend(() => start ? api.put(`/expenses/claims/${start.id}`, body) : api.post('/expenses/claims', body), () => { message(t('sent')); onClose(); });
  const check = useQuery({
    queryKey: ['claim-check', asked, start?.id], enabled: !!asked && !send.isPending, retry: false,
    queryFn: () => api.post<ClaimPayload>(`/expenses/claims/check${start ? `?except=${start.id}` : ''}`, JSON.parse(asked)),
  });
  return (
    <FormDialog title={t('askClaim')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || !isFull || !!check.error} onSubmit={() => send.mutate(undefined)}>
      {forOthers && <PersonPicker label={t('employee')} own value={person} onChange={(p) => { setPerson(p); setTrip(''); setLines(lines.filter((l) => !l.chargeId)); }} />}
      <Field label={t('whatFor')}><input required maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} /></Field>
      {usable.length > 0 && (
        <Field label={t('trip')}>
          <select value={tripId} onChange={(e) => { const next = usable.find((x) => x.id === e.target.value); setTrip(e.target.value); setDays(String(next && next.perDay > 0 ? next.days : 0)); if (next && !title) setTitle(next.purpose); }}>
            <option value="">{t('noTrip')}</option>{usable.map((x) => <option key={x.id} value={x.id}>{x.purpose} ({date(x.from)})</option>)}
          </select>
        </Field>
      )}
      {trip && trip.perDay > 0 && <Field label={t('allowanceDays', { amount: money(trip.perDay) })}><input type="number" min={0} max={trip.days} step={0.5} value={days} onChange={(e) => setDays(e.target.value)} /></Field>}
      {charges.length > 0 && (
        <div className="wide">
          <h3>{t('openCharges')}</h3>
          <ul className="requests">{charges.map((c) => (
            <li key={c.id}><b>{c.seller}</b><span>{date(c.on)}</span><span>{money(c.amount)}</span>
              <button type="button" className="link" onClick={() => setLines([...lines.filter((l) => l.typeId || l.amount || l.note), { ...emptyLine(), date: c.on, amount: String(c.amount), note: c.seller, chargeId: c.id }])}>{t('addToClaim')}</button></li>
          ))}</ul>
        </div>
      )}
      <div className="wide">
        {lines.map((line, i) => (
          <LineForm key={line.key} line={line} index={i} setup={setup.data} set={(part) => set(i, part)} remove={lines.length > 1 || (trip && trip.perDay > 0) ? () => setLines(lines.filter((_, k) => k !== i)) : undefined}
            findings={check.data?.findings.filter((f) => f.line === i + 1) ?? []} />
        ))}
        <button type="button" className="link" onClick={() => setLines([...lines, emptyLine()])}>{t('addLine')}</button>
      </div>
      <div className="wide">
        <ErrorNote error={check.error} />
        {check.data && <p className="notice">{t('claimComesTo', { total: money(check.data.total) })}{check.data.advance > 0 && ` ${t('claimAdvance', { amount: money(check.data.advance) })}`}
          {' '}{t(check.data.payable < 0 ? 'claimOwes' : 'claimGets', { amount: money(Math.abs(check.data.payable)) })}</p>}
      </div>
    </FormDialog>
  );
}

/** Written down at once, because lines come and go. */
function LineMore({ value, onChange, without }: { without?: string[]; value: More; onChange: (more: More) => void }) {
  const box = useRef<HTMLDivElement>(null);
  const change = () => {
    const data = new FormData();
    box.current!.querySelectorAll<HTMLInputElement>('input[name]').forEach((x) => data.set(x.name, x.value));
    const more = readMore('lineMore', data);
    onChange({ ...more, ...Object.fromEntries(without?.map((x) => [x, value[x]]) ?? []) });
  };
  return <div ref={box} className="wide" onChange={change}><MoreFolded form="lineMore" start={value} without={without} /></div>;
}

function LineForm({ line, index, setup, set, remove, findings }: {
  line: Line; index: number; setup?: ExpenseSetup; set: (part: Partial<Line> | ((line: Line) => Partial<Line>)) => void; remove?: () => void; findings: ClaimPayload['findings'];
}) {
  const { t } = useI18n();
  const money = useMoney();
  const perKilometre = line.chargeId ? null : setup?.types.find((x) => x.id === line.typeId)?.rules.perKilometre;
  const [isForeign, setForeign] = useState(!!line.currency);
  const upload = useSend(async (file: File) => {
    const data = new FormData();
    data.set('file', file);
    const { id } = await api.post<{ id: string }>('/expenses/receipts', data);
    set({ receiptId: id });
    if (!setup?.canReadReceipts) return false;
    // Reading is a help only. The receipt stays, also when it cannot be read.
    const read = await api.post<{ seller: string | null; date: string | null; total: number | null; currency: string | null; typeCode: string | null }>(`/expenses/receipts/${id}/read`, {}).catch(() => null);
    if (!read) return false;
    const type = setup.types.find((x) => x.code === read.typeCode);
    // Nothing the person typed is replaced.
    set((now) => ({ ...(read.date && now.date === today() && { date: read.date }), ...(type && !now.typeId && { typeId: type.id }), ...(read.seller && !now.note && { note: read.seller.slice(0, 200) }),
      ...(read.total && !now.amount && !now.currency && { amount: String(read.total) }) }));
    return true;
  });
  return (
    <fieldset className="line">
      <legend>{t('lineN', { n: index + 1 })} {line.chargeId && <span className="status">{t('onCard')}</span>} {remove && <button type="button" className="link" onClick={remove}>{t('remove')}</button>}</legend>
      <div className="form">
        <Field label={t('date')}><input type="date" required max={today()} readOnly={!!line.chargeId} value={line.date} onChange={(e) => set({ date: e.target.value })} /></Field>
        <Field label={t('expenseKind')}>
          <select required value={line.typeId} onChange={(e) => set({ typeId: e.target.value })}><option value="">{t('choose')}</option>{setup?.types.filter((x) => x.rules.isActive || x.id === line.typeId).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select>
        </Field>
        {perKilometre ? <Field label={`${t('lineMore.kilometres')} (${t('perKilometreOf', { amount: money(perKilometre) })})`}><input type="number" min={0.1} step="0.1" required value={String(line.more.kilometres ?? '')} onChange={(e) => set({ more: { ...line.more, kilometres: e.target.value ? Number(e.target.value) : null } })} /></Field>
          : !isForeign && <Field label={t('amount')}><input type="number" readOnly={!!line.chargeId} min={0.01} step="0.01" required value={line.amount} onChange={(e) => set({ amount: e.target.value })} /></Field>}
        {isForeign && !perKilometre && <>
          <Field label={t('currencyCode')}><input required minLength={3} maxLength={3} value={line.currency} onChange={(e) => set({ currency: e.target.value.toUpperCase() })} /></Field>
          <Field label={t('amountThere')}><input type="number" min={0.01} step="0.01" required value={line.foreign} onChange={(e) => set({ foreign: e.target.value })} /></Field>
          <Field label={t('exchangeRate')}><input type="number" min={0.0001} step="any" required value={line.rate} onChange={(e) => set({ rate: e.target.value })} /></Field>
        </>}
        <Field label={t('note')}><input maxLength={200} value={line.note} onChange={(e) => set({ note: e.target.value })} /></Field>
        <Field label={t(upload.isPending ? 'readingReceipt' : line.receiptId ? 'receiptAdded' : 'receiptFile')}>
          <input type="file" accept=".pdf,.jpg,.jpeg,.png" disabled={upload.isPending} onChange={(e) => e.target.files?.[0] && upload.mutate(e.target.files[0])} />
        </Field>
        {line.chargeId ? <label className="check"><input type="checkbox" checked={line.isPrivate} onChange={(e) => set({ isPrivate: e.target.checked })} />{t('wasPrivate')}</label> : !perKilometre && <label className="check"><input type="checkbox" checked={isForeign} onChange={(e) => { setForeign(e.target.checked); set({ currency: '', foreign: '', rate: '' }); }} />{t('otherCurrency')}</label>}
      </div>
      <LineMore key={perKilometre ? 'own' : 'any'} without={perKilometre ? ['kilometres'] : undefined} value={line.more} onChange={(more) => set({ more })} />
      <ErrorNote error={upload.error} />
      {upload.data && <p className="hint">{t('receiptRead')}</p>}
      {findings.length > 0 && <p className="chips">{findings.map((f) => <span key={f.code} className="status wait">{t(`finding.${f.code}`)}{f.detail && `: ${money(Number(f.detail))}`}</span>)}</p>}
    </fieldset>
  );
}

function Trips({ all, me, edit, onEdited }: ListProps) {
  const { t, date } = useI18n();
  const money = useMoney();
  const message = useMessage();
  const trips = useApi<TripRow[]>(`/trips?all=${all}`);
  const [asking, setAsking] = useState(false);
  const [paying, setPaying] = useState<TripRow>();
  const [cancelling, setCancelling] = useState<TripRow>();
  const canPay = all && me.roles.includes('Payroll');
  const pay = useSave((form) => api.post(`/trips/${paying!.id}/advance`, { on: form.get('on') }), () => setPaying(undefined));
  const cancel = useSend((id: string) => api.post(`/trips/${id}/cancel`, {}), () => { message(t('tripCancelled')); setCancelling(undefined); });
  const returned = trips.data?.find((x) => x.id === edit);
  return (
    <Card title={t(all ? 'expenses.allTrips' : 'expenses.trips')} actions={(!all || canPay) && <button className="primary" onClick={() => setAsking(true)}>{t('askTrip')}</button>}>
      <Loaded query={trips}>{(list) => list.length === 0 ? <p className="empty">{t('noTrips')}</p> : (
        <ul className="requests">
          {list.map((x) => (
            <li key={x.id}>
              <b>{all && `${x.employee}: `}{x.purpose}</b><span>{x.destination} · {date(x.from)}{x.to !== x.from && ` – ${date(x.to)}`}</span>
              <span>{t('expectedCost', { amount: money(x.estimate + x.perDay * x.days) })}{x.advance > 0 && ` · ${t('advance')}: ${money(x.advance)}${x.advancePaidOn ? ` (${t('paidOn')}: ${date(x.advancePaidOn)})` : ''}`}</span>
              <Status value={x.status} />
              {canPay && x.status === 'Approved' && x.advance > 0 && !x.advancePaidOn && x.employmentId !== me.employmentId && <button className="link" onClick={() => setPaying(x)}>{t('payAdvance')}</button>}
              {x.status === 'Approved' && !x.isClaimed && !x.advancePaidOn && (x.employmentId === me.employmentId || canPay) && <button className="link" onClick={() => setCancelling(x)}>{t('cancelTrip')}</button>}
            </li>
          ))}
        </ul>
      )}</Loaded>
      {(asking || returned) && <TripDialog key={returned?.id} start={returned} forOthers={all && !returned} onClose={() => { setAsking(false); if (edit) onEdited(); }} />}
      {paying && (
        <FormDialog title={t('payAdvance')} submit={t('markPaid')} onClose={() => setPaying(undefined)} error={pay.error} busy={pay.isPending} onSubmit={(form) => pay.mutate(form)}>
          <p className="wide">{t('payNowNote', { name: paying.employee ?? '', amount: money(paying.advance) })}</p>
          <Field label={t('paidOn')}><input name="on" type="date" required max={today()} defaultValue={today()} /></Field>
        </FormDialog>
      )}
      {cancelling && (
        <FormDialog title={t('cancelTrip')} submit={t('cancelTrip')} onClose={() => setCancelling(undefined)} error={cancel.error} busy={cancel.isPending} onSubmit={() => cancel.mutate(cancelling.id)}>
          <p className="wide">{t('cancelTripNote', { name: cancelling.purpose })}</p>
        </FormDialog>
      )}
    </Card>
  );
}

function TripDialog({ start, forOthers, onClose }: { start?: TripRow; forOthers: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const setup = useApi<ExpenseSetup>('/expenses/setup');
  const [person, setPerson] = useState<Choice | null>(null);
  const [from, setFrom] = useState(start?.from ?? '');
  const [rateId, setRate] = useState(start?.rateId ?? '');
  const [legs, setLegs] = useState<TripLeg[]>(start?.legs ?? []);
  const send = useSend((form: FormData) => {
    const body = { ...Object.fromEntries(form), employmentId: person?.id ?? null, from, rateId: rateId || null, estimate: Number(form.get('estimate')), advance: Number(form.get('advance')), legs, more: readMore('tripMore', form) };
    return start ? api.put(`/trips/${start.id}`, body) : api.post('/trips', body);
  }, () => { message(t('sent')); onClose(); });
  const setLeg = (index: number, part: Partial<TripLeg>) => setLegs(legs.map((l, i) => (i === index ? { ...l, ...part } : l)));
  return (
    <FormDialog title={t('askTrip')} submit={t('submit')} onClose={onClose} error={send.error} busy={send.isPending || (forOthers && !person)} onSubmit={(form) => send.mutate(form)}>
      {forOthers && <div className="wide"><PersonPicker label={t('employee')} own value={person} onChange={setPerson} /></div>}
      <Field label={t('purpose')}><input name="purpose" required maxLength={200} defaultValue={start?.purpose} /></Field>
      <Field label={t('destination')}><input name="destination" required maxLength={200} defaultValue={start?.destination} /></Field>
      <Field label={t('from')}><input type="date" required value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
      <Field label={t('to')}><input name="to" type="date" required min={from} defaultValue={start?.to} /></Field>
      <Field label={t('dailyAllowance')}><select value={rateId} onChange={(e) => setRate(e.target.value)}><option value="">{t('notChosen')}</option>{setup.data?.rates.filter((r) => r.rules.isActive || r.id === rateId).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</select></Field>
      <Field label={t('otherCosts')}><input name="estimate" type="number" min={0} step="0.01" required defaultValue={start?.estimate ?? 0} /></Field>
      <Field label={t('advanceWanted')}><input name="advance" type="number" min={0} step="0.01" required defaultValue={start?.advance ?? 0} /></Field>
      <div className="wide">
        {legs.map((l, i) => (
          <fieldset key={i} className="line">
            <legend>{t('partN', { n: i + 1 })} <button type="button" className="link" onClick={() => setLegs(legs.filter((_, k) => k !== i))}>{t('remove')}</button></legend>
            <div className="form four">
              <Field label={t('date')}><input type="date" required value={l.date} onChange={(e) => setLeg(i, { date: e.target.value })} /></Field>
              <Field label={t('legFrom')}><input required maxLength={100} value={l.from} onChange={(e) => setLeg(i, { from: e.target.value })} /></Field>
              <Field label={t('legTo')}><input required maxLength={100} value={l.to} onChange={(e) => setLeg(i, { to: e.target.value })} /></Field>
              <Field label={t('legBy')}><input required maxLength={100} value={l.by} onChange={(e) => setLeg(i, { by: e.target.value })} /></Field>
            </div>
          </fieldset>
        ))}
        <button type="button" className="link" onClick={() => setLegs([...legs, { date: legs.at(-1)?.date ?? from, from: legs.at(-1)?.to ?? '', to: '', by: '' }])}>{t('addLeg')}</button>
      </div>
      <MoreFolded form="tripMore" start={start?.more} title={t('tripMore.title')} />
      <p className="wide hint">{t('tripNote')}</p>
    </FormDialog>
  );
}
