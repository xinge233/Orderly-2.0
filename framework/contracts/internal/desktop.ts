export type Operation = 'start' | 'read' | 'switch' | 'fault' | 'unload'
export interface Definition {
  id: string
  title: string
  viewLabel: string
  description: string
  editions: string[]
  tool: string
}
export interface Active { edition: string; generation: number; pid: number }
export interface Request {
  version?: string
  tool?: string
  args?: Record<string, string>
  generation?: number
}
export interface Reply {
  id: number
  current: Active | null
  definition: Definition | null
  data?: { module: Active; result: unknown }
  error?: string
}
