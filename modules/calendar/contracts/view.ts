export interface Entry {
  id: string
  title: string
  start: string
  end: string
  place: string
  category: string
}
export interface Agenda { date: string; edition: string; items: Entry[] }

export interface CalendarBindings {
  busy: boolean
  error: string
  edition: string
  preview: boolean
  manage(): void
  chosen: Date
  weekNames: string[]
  today(): Date
  isToday: boolean
  select(date: Date): void
  key(date: Date): string
  plus(day: Date, delta: number): Date
  week: {w: string; date: Date}[]
  month: Date
  cells: Date[]
  shiftMonth(delta: number): void
  visible: Entry[]
  filter: string
  expanded: string
  category(name: string): string
}
