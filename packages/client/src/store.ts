// Read and update one bounded collection inside a single IndexedDB transaction.
export async function collection<Row>(name: string, initial: () => Row) {
  const db = await new Promise<IDBDatabase>((resolve, reject) => {
    const req = indexedDB.open('inertia-net-offline', 1)
    req.onupgradeneeded = () => req.result.createObjectStore('work')
    req.onerror = () => reject(req.error)
    req.onsuccess = () => resolve(req.result)
  })
  db.onversionchange = () => db.close()

  function transaction<T>(write: boolean, action: (table: Row) => T): Promise<T> {
    return new Promise((resolve, reject) => {
      const tx = db.transaction('work', write ? 'readwrite' : 'readonly')
      const store = tx.objectStore('work')
      const request = store.get(name)
      let result: T
      tx.oncomplete = () => resolve(result)
      tx.onabort = () => reject(tx.error ?? new Error('Storage unavailable'))
      request.onsuccess = () => {
        try {
          const table: Row = request.result ?? initial()
          result = action(table)
          if (write) store.put(table, name)
        } catch (error) { reject(error); tx.abort() }
      }
    })
  }
  return { transaction, close: () => db.close() }
}
