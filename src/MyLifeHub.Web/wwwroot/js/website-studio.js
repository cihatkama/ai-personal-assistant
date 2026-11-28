(() => {
    // FR-WEB-02: Form alanları değiştikçe canlı önizlemeyi anında güncelle
    const bindLiveText = (inputId, previewId, fallback) => {
        const input = document.getElementById(inputId);
        const preview = document.getElementById(previewId);
        if (!input || !preview) return;
        input.addEventListener("input", () => {
            const val = input.value.trim();
            preview.textContent = val || fallback;
        });
    };

    bindLiveText("FullName", "previewFullName", "Ad Soyad");
    bindLiveText("ProfessionalTitle", "previewTitle", "Mesleki unvan");
    bindLiveText("Biography", "previewBio", "");

    const skillsInput = document.getElementById("SkillsText");
    const previewSkills = document.getElementById("previewSkills");
    if (skillsInput && previewSkills) {
        skillsInput.addEventListener("input", () => {
            const items = skillsInput.value
                .split(/[,;\n]/)
                .map(s => s.trim())
                .filter(Boolean);
            previewSkills.innerHTML = "";
            items.forEach(skill => {
                const span = document.createElement("span");
                span.className = "mlh-chip";
                span.textContent = skill;
                previewSkills.appendChild(span);
            });
        });
    }

    // Modal yardımcıları
    const openModal = (id) => {
        const el = document.getElementById(id);
        if (el) el.hidden = false;
    };

    const closeModal = (id) => {
        const el = document.getElementById(id);
        if (el) el.hidden = true;
    };

    document.querySelectorAll("[data-close-modal]").forEach(btn => {
        btn.addEventListener("click", () => closeModal(btn.getAttribute("data-close-modal")));
    });

    ["publishConfirmModal", "proposalModal", "versionPreviewModal"].forEach(id => {
        const backdrop = document.getElementById(id);
        if (!backdrop) return;
        backdrop.addEventListener("click", (e) => {
            if (e.target === backdrop) backdrop.hidden = true;
        });
    });

    // FR-WEB-04: Açık onay modalı
    const publishBtn = document.getElementById("openPublishModalBtn");
    if (publishBtn) {
        publishBtn.addEventListener("click", () => openModal("publishConfirmModal"));
    }

    // FR-WEB-03: Yayın önerisi inceleme modalı
    document.querySelectorAll("[data-open-proposal]").forEach(btn => {
        btn.addEventListener("click", () => {
            document.getElementById("proposalRecordId").value = btn.getAttribute("data-record-id") || "";
            document.getElementById("proposalCustomTitle").value = btn.getAttribute("data-record-title") || "";
            document.getElementById("proposalCustomSummary").value = btn.getAttribute("data-record-summary") || "";
            const link = document.getElementById("proposalSourceLink");
            const href = btn.getAttribute("data-record-source") || "#";
            link.href = href;
            link.textContent = href;
            openModal("proposalModal");
        });
    });

    // FR-WEB-07: Önceki yayın sürümünü önizleme
    document.querySelectorAll("[data-preview-version]").forEach(btn => {
        btn.addEventListener("click", async () => {
            const ver = btn.getAttribute("data-preview-version");
            const titleEl = document.getElementById("versionPreviewTitle");
            const metaEl = document.getElementById("versionPreviewMeta");
            const bodyEl = document.getElementById("versionPreviewBody");

            titleEl.textContent = `Sürüm v${ver} Önizleme`;
            metaEl.textContent = "Yükleniyor...";
            bodyEl.innerHTML = `<p class="mlh-muted">Sürüm detayları getiriliyor...</p>`;
            openModal("versionPreviewModal");

            try {
                const res = await fetch(`/Website/VersionPreview/${encodeURIComponent(ver)}`);
                if (!res.ok) throw new Error("Sürüm bulunamadı.");
                const v = await res.json();
                metaEl.textContent = `${v.fullName} · ${v.professionalTitle || ""}`;
                const worksHtml = (v.selectedWorks || [])
                    .map(w => `<li><strong>${escapeHtml(w.title)}</strong> (${escapeHtml(w.dateLabel || "")})</li>`)
                    .join("");
                const skillsHtml = (v.skills || [])
                    .map(s => `<span class="mlh-chip">${escapeHtml(s)}</span>`)
                    .join("");
                bodyEl.innerHTML = `
                    <div class="mlh-summary-box">
                        <div><strong>Ad soyad:</strong> ${escapeHtml(v.fullName)}</div>
                        <div><strong>Mesleki unvan:</strong> ${escapeHtml(v.professionalTitle || "-")}</div>
                        <div><strong>Biyografi:</strong> ${escapeHtml(v.biography || "-")}</div>
                        <div><strong>Adres:</strong> <code>/p/${escapeHtml(v.publicSlug)}</code></div>
                    </div>
                    ${skillsHtml ? `<div style="margin-top:12px;"><strong>Yetkinlikler:</strong><div class="mlh-chip-list" style="margin-top:6px;">${skillsHtml}</div></div>` : ""}
                    ${worksHtml ? `<div style="margin-top:12px;"><strong>Seçili Çalışmalar:</strong><ul class="mlh-checklist" style="margin-top:6px;">${worksHtml}</ul></div>` : ""}
                `;
            } catch {
                metaEl.textContent = "Hata";
                bodyEl.innerHTML = `<div class="mlh-response-box is-error">Sürüm önizlemesi yüklenemedi.</div>`;
            }
        });
    });

    // FR-WEB-08: Site Stüdyosu AI profil önerisi
    const aiBtn = document.getElementById("studioAiSuggestBtn");
    const aiBox = document.getElementById("studioAiResponseBox");
    if (aiBtn && aiBox) {
        aiBtn.addEventListener("click", async () => {
            aiBtn.disabled = true;
            aiBox.hidden = false;
            aiBox.classList.remove("is-error");
            aiBox.textContent = "Öneriler hazırlanıyor...";

            try {
                const res = await fetch("/Website/SuggestAi", { method: "POST" });
                const data = await res.json();
                if (data.isSuccess) {
                    aiBox.textContent = data.content;
                } else {
                    aiBox.classList.add("is-error");
                    aiBox.textContent = data.errorMessage || "Yapay zekâ önerisi alınamadı.";
                }
            } catch {
                aiBox.classList.add("is-error");
                aiBox.textContent = "Sunucuya erişilemedi.";
            } finally {
                aiBtn.disabled = false;
            }
        });
    }

    function escapeHtml(str) {
        return String(str ?? "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;");
    }
})();
