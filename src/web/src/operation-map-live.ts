import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { csrfHeaders } from './api'
import type { MapPositionUpdate } from './operation-map'

export type MapLiveState = 'connecting' | 'connected' | 'reconnecting' | 'polling'

// One immutable company/unit subscription per connection. Late callbacks from a previous
// connection cannot update the current map or restart a connection after unmount/logout.
export class OperationMapLive {
  private connection?: HubConnection
  private scope = ''
  private revision = 0
  private retry?: ReturnType<typeof setTimeout>
  private disposed = false
  constructor(private readonly position: (update: MapPositionUpdate) => void,
    private readonly state: (value: MapLiveState) => void,
    private readonly reconcile: () => Promise<boolean>, private readonly accessChanged: () => void,
    private readonly itineraryChanged?: (change: { tenantId: string; unitId: string; shiftId: string }) => void) {}

  async connect(tenantId: string, unitId: string) {
    const scope = `${tenantId}:${unitId}`
    if (this.disposed || scope === this.scope) return
    const previous = this.connection
    this.connection = undefined
    clearTimeout(this.retry)
    this.scope = scope
    const revision = ++this.revision
    this.state('connecting')
    await previous?.stop()
    if (this.disposed || revision !== this.revision) return
    await this.start(tenantId, unitId, revision)
  }

  private async start(tenantId: string, unitId: string, revision: number) {
    if (revision !== this.revision) return
    let connection: HubConnection | undefined
    try {
      const headers = await csrfHeaders()
      if (revision !== this.revision) return
      connection = new HubConnectionBuilder()
        .withUrl(`/api/v1/tenants/${tenantId}/operation-map/live?unitId=${unitId}`, { headers, timeout: 10_000 })
        .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000])
        .configureLogging(LogLevel.None).build()
      this.connection = connection
      const current = () => revision === this.revision && this.connection === connection
      const ready = async () => {
        if (!current()) return
        const reconciled = await this.reconcile()
        if (!current()) return
        if (reconciled && connection!.state === HubConnectionState.Connected) this.state('connected')
        else await connection!.stop()
      }
      connection.on('PositionUpdated', (update: MapPositionUpdate) => { if (current()) this.position(update) })
      connection.on('ItineraryChanged', change => { if (current()) this.itineraryChanged?.(change) })
      connection.on('AccessChanged', () => {
        if (!current()) return
        const stopped = this.stop(), stoppedRevision = this.revision
        void stopped.then(() => { if (!this.disposed && stoppedRevision === this.revision) this.accessChanged() })
      })
      connection.onreconnecting(() => { if (current()) this.state('reconnecting') })
      connection.onreconnected(ready)
      connection.onclose(() => {
        if (!current()) return
        this.connection = undefined
        this.state('polling')
        this.schedule(tenantId, unitId, revision)
      })
      await connection.start()
      await ready()
    } catch {
      if (revision !== this.revision) return
      this.connection = undefined
      await connection?.stop()
      if (revision !== this.revision) return
      this.state('polling')
      this.schedule(tenantId, unitId, revision)
    }
  }

  private schedule(tenantId: string, unitId: string, revision: number) {
    clearTimeout(this.retry)
    this.retry = setTimeout(() => { void this.start(tenantId, unitId, revision) }, 10_000)
  }

  async stop() {
    this.revision++
    this.scope = ''
    clearTimeout(this.retry)
    const connection = this.connection
    this.connection = undefined
    this.state('polling')
    await connection?.stop()
  }

  async dispose() { this.disposed = true; await this.stop() }
}
