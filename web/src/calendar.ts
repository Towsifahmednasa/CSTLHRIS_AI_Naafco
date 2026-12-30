/** An appointment as a file that every calendar program opens (RFC 5545). */
export function saveAppointment(title: string, at: string, minutes: number, place?: string | null) {
  const moment = (ms: number) => new Date(ms).toISOString().replace(/[-:]|\.\d{3}/g, '');
  const text = (value: string) => value.replace(/[\\;,]/g, (c) => `\\${c}`).replace(/\r?\n/g, '\\n');
  const start = new Date(at).getTime();
  const lines = [
    'BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//HRMS//Interview//EN', 'BEGIN:VEVENT', `UID:${start}-${title.length}@hrms`, `DTSTAMP:${moment(Date.now())}`,
    `DTSTART:${moment(start)}`, `DTEND:${moment(start + minutes * 60_000)}`, `SUMMARY:${text(title)}`, `LOCATION:${text(place ?? '')}`, 'END:VEVENT', 'END:VCALENDAR', '',
  ];
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([lines.join('\r\n')], { type: 'text/calendar' }));
  link.download = 'interview.ics';
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}
