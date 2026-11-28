(() => {
    const modal = document.getElementById("assistantModal");
    const openBtn = document.getElementById("openAssistantBtn");
    const closeBtn = document.getElementById("closeAssistantBtn");
    const statusText = document.getElementById("assistantStatusText");
    const form = document.getElementById("assistantForm");
    const promptInput = document.getElementById("assistantPrompt");
    const submitBtn = document.getElementById("assistantSubmitBtn");
    const responseBox = document.getElementById("assistantResponseBox");

    if (!modal || !openBtn || !closeBtn || !form) return;

    const loadStatus = async () => {
        try {
            const res = await fetch("/api/assistant/status");
            const data = await res.json();
            statusText.textContent = data.message || "";
        } catch {
            statusText.textContent = "Asistan durumu alınamadı.";
        }
    };

    const openModal = () => {
        modal.hidden = false;
        loadStatus();
        promptInput.focus();
    };

    const closeModal = () => {
        modal.hidden = true;
    };

    openBtn.addEventListener("click", openModal);
    closeBtn.addEventListener("click", closeModal);
    modal.addEventListener("click", (e) => {
        if (e.target === modal) closeModal();
    });

    form.addEventListener("submit", async (e) => {
        e.preventDefault();
        const prompt = promptInput.value.trim();
        if (!prompt) return;

        submitBtn.disabled = true;
        responseBox.hidden = false;
        responseBox.classList.remove("is-error");
        responseBox.textContent = "Yanıt hazırlanıyor...";

        try {
            const res = await fetch("/api/assistant/ask", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({
                    prompt,
                    moduleContext: form.dataset.module || "Home"
                })
            });

            const data = await res.json();
            if (data.isSuccess) {
                responseBox.textContent = data.content;
            } else {
                responseBox.classList.add("is-error");
                responseBox.textContent = data.errorMessage || data.error || "Bir hata oluştu.";
            }
        } catch {
            responseBox.classList.add("is-error");
            responseBox.textContent = "Sunucuya erişilemedi.";
        } finally {
            submitBtn.disabled = false;
        }
    });
})();
