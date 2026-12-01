window.smartSearchConversations = (() => {
    const databaseName = "SmartSearchAI";
    const storeName = "conversations";
    const maximumConversations = 100;

    function openDatabase() {
        return new Promise((resolve, reject) => {
            const request = indexedDB.open(databaseName, 1);
            request.onupgradeneeded = () => {
                const database = request.result;
                if (!database.objectStoreNames.contains(storeName)) {
                    const store = database.createObjectStore(storeName, { keyPath: "id" });
                    store.createIndex("updatedAt", "updatedAt");
                }
            };
            request.onsuccess = () => resolve(request.result);
            request.onerror = () => reject(request.error);
        });
    }

    async function execute(mode, operation) {
        const database = await openDatabase();
        try {
            return await new Promise((resolve, reject) => {
                const transaction = database.transaction(storeName, mode);
                const request = operation(transaction.objectStore(storeName));
                request.onsuccess = () => resolve(request.result);
                request.onerror = () => reject(request.error);
            });
        } finally {
            database.close();
        }
    }

    async function list() {
        const items = await execute("readonly", store => store.getAll());
        return items.sort((left, right) => new Date(right.updatedAt) - new Date(left.updatedAt));
    }

    async function put(conversation) {
        await execute("readwrite", store => store.put(conversation));
        const items = await list();
        for (const item of items.slice(maximumConversations))
            await remove(item.id);
    }

    function get(id) {
        return execute("readonly", store => store.get(id));
    }

    function remove(id) {
        return execute("readwrite", store => store.delete(id));
    }

    return { list, get, put, remove };
})();
