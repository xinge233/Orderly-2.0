import type { ModuleView } from '../../framework/contracts/public/view'

export const mount: ModuleView['mount'] = (element, initial) => {
  let context = initial
  let request = 0
  return {
    async refresh(next = context) {
      context = next
      const token = ++request
      const reply = await next.call('example_echo', { message: 'hello' }) as { message: string }
      if (request === token) element.textContent = reply.message
    },
    dispose() {
      request++
      element.replaceChildren()
    }
  }
}
