export type Operation = 'start' | 'read' | 'switch' | 'fault' | 'unload'
export interface Definition {
  id: string
  title: string
  viewLabel: string
  description: string
  editions: string[]
  tool: string
  additionalTools?: string[]
}
export interface Active { edition: string; generation: number; pid: number }
export interface Request {
  version?: string
  tool?: string
  args?: Record<string, unknown>
  generation?: number
}
export interface Reply {
  features?: Feature[]
  id: number
  current: Active | null
  definition: Definition | null
  data?: { module: Active; result: unknown }
  error?: string
}

export interface Feature {id:string; label:string; kind:string; toolApi:number; edition:string; actions:{op:string}[]}
export type Management = 'desk' | 'dashboard' | 'module' | 'connect' | 'reconnect' | 'disable' | 'remove' |
  'grant' | 'invoke' | 'simulate' | 'cancel' | 'export' | 'revoke'
export interface Route {
  source: string
  version: string
  alias: string
  allowed: boolean
  builtin: boolean
  tool: { name: string; description: string; input: Record<string,unknown>; output?: unknown; readOnly: boolean }
}
export interface Dashboard {
  routes: Route[]
  services: { id:string; kind:string; target:string; connected:boolean; changed:boolean }[]
  modules: { id:string; title:string; description:string; current:Active|null; editions:string[] }[]
  history: { time:string; caller:string; source:string; tool:string; status:string; fields:string[]; duration:number }[]
  samples: Record<string,unknown>
  sharing: { source:string; name:string; state:string } | null
}
