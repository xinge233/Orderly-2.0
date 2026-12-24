import { createApp } from 'vue'
import type { ModuleView } from '../../../framework/contracts/public/view'
import { createCalendar } from './calendar'
import Agenda from '../themes/default/Agenda.vue'

export const mount: ModuleView['mount'] = (element, context) => {
  const calendar = createCalendar(context)
  const app = createApp(Agenda, { state: calendar.state })
  app.mount(element)
  return {
    refresh: calendar.refresh,
    dispose() { calendar.cancel(); app.unmount() }
  }
}
