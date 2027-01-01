// Queue all reads and writes synchronously inside the transaction. Resolve only after commit.
export async function database() {
  const db = await new Promise<IDBDatabase>((resolve, reject) => {
    const req = indexedDB.open('inertia-net-offline', 1)
    req.onupgradeneeded = () => req.result.createObjectStore('work')
    req.onerror = () => reject(req.error)
    req.onsuccess = () => resolve(req.result)
  })
  db.onversionchange = () => db.close()

  function transaction<T>(key: IDBValidKey, write: boolean, action: (value: unknown, store: IDBObjectStore, prior: unknown) => T,
    readFirst?: IDBValidKey): Promise<T> {
    return new Promise((resolve, reject) => {
      const tx = db.transaction('work', write ? 'readwrite' : 'readonly')
      const store = tx.objectStore('work')
      // IndexedDB delivers requests in order. Queue both before yielding to avoid an extra round trip.
      const prior = readFirst === undefined ? undefined : store.get(readFirst)
      const request = store.get(key)
      let result: T
      tx.oncomplete = () => resolve(result)
      tx.onabort = () => reject(tx.error ?? new Error('Storage unavailable'))
      request.onsuccess = () => {
        try { result = action(request.result, store, prior?.result) }
        catch (error) { reject(error); tx.abort() }
      }
    })
  }
  return { transaction, close: () => db.close() }
}

// Small public document collections still fit in a single record.
export async function collection<Row>(name: string, initial: () => Row) {
  const db = await database()
  function transaction<T>(write: boolean, action: (table: Row) => T) {
    return db.transaction(name, write, (value, store) => {
      const table = value === undefined ? initial() : value as Row
      const result = action(table)
      if (write) store.put(table, name)
      return result
    })
  }
  return { transaction, close: db.close }
}
