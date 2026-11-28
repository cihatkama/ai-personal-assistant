(() => {
    const form = document.getElementById("profileDraftForm");
    const publishBtn = document.getElementById("openPublishModalBtn");
    const unsavedBadge = document.getElementById("unsavedChangesBadge");

    // K2: Formda kaydedilmemiş değişiklik varsa yayın butonunu kilitle (önizleme-yayın tutarlılığı)
    const markDirty = () => {
        if (unsavedBadge) unsavedBadge.hidden = false;
        if (publishBtn) {
            publishBtn.disabled = true;
            publishBtn.title = "Önce 'Taslağı kaydet' ile değişiklikleri kaydedin (FR-WEB-04).";
        }
    };

    if (form) {
        form.addEventListener("input", markDirty);
        form.addEventListener("change", markDirty);
    }

    // FR-WEB-02 & Ö5: Canlı önizleme güncellemeleri
    const bindLiveText = (inputId, previewId, fallback) => {
        const input = document.getElementById(inputId);
        const preview = document.getElementById(previewId);
        if (!input || !preview) return;
        input.addEventListener("input", () => {
            preview.textContent = input.value.trim() || fallback;
        });
    };

    bindLiveText("FullName", "previewFullName", "Ad Soyad");
    bindLiveText("ProfessionalTitle", "previewTitle", "Mesleki unvan");
    bindLiveText("Biography", "previewBio", "");

    const skillsInput = document.getElementById("SkillsText");
    const previewSkills = document.getElementById("previewSkills");
    if (skillsInput && previewSkills) {
        skillsInput.addEventListener("input", () => {
            const items = skillsInput.value.split(/[,;\n]/).map(s => s.trim()).filter(Boolean);
            previewSkills.innerHTML = "";
            items.forEach(skill => {
                const span = document.createElement("span");
                span.className = "mlh-chip";
                span.textContent = skill;
                previewSkills.appendChild(span);
            });
        });
    }

    const expInput = document.getElementById("ExperiencesText");
    const previewExp = document.getElementById("previewExperiences");
    if (expInput && previewExp) {
        expInput.addEventListener("input", () => {
            const lines = expInput.value.split(/\r?\n/).map(s => s.trim()).filter(Boolean);
            previewExp.innerHTML = lines.map(line => {
                const p = line.split("|").map(x => x.trim());
                return `<div class="mlh-timeline-item">
                    <div class="mlh-row-title">${escapeHtml(p[0] || "")}${p[1] ? ` <span class="mlh-muted">· ${escapeHtml(p[1])}</span>` : ""}</div>
                    ${p[2] ? `<div class="mlh-row-sub">${escapeHtml(p[2])}</div>` : ""}
                    ${p[3] ? `<div class="mlh-row-sub">${escapeHtml(p[3])}</div>` : ""}
                </div>`;
            }).join("");
        });
    }

    const eduInput = document.getElementById("EducationText");
    const previewEdu = document.getElementById("previewEducation");
    if (eduInput && previewEdu) {
        eduInput.addEventListener("input", () => {
            const lines = eduInput.value.split(/\r?\n/).map(s => s.trim()).filter(Boolean);
            previewEdu.innerHTML = lines.map(line => {
                const p = line.split("|").map(x => x.trim());
                return `<div class="mlh-timeline-item">
                    <div class="mlh-row-title">${escapeHtml(p[0] || "")}</div>
                    <div class="mlh-row-sub">${escapeHtml(p[1] || "")}${p[2] ? ` · ${escapeHtml(p[2])}` : ""}</div>
                </div>`;
            }).join("");
        });
    }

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

    ["publishConfirmModal", "proposalModal", "versionPreviewModal", "editWorkModal"].forEach(id => {
        const backdrop = document.getElementById(id);
        if (!backdrop) return;
        backdrop.addEventListener("click", (e) => {
            if (e.target === backdrop) backdrop.hidden = true;
        });
    });

    if (publishBtn) {
        publishBtn.addEventListener("click", () => {
            const nameInput = document.getElementById("FullName");
            const titleInput = document.getElementById("ProfessionalTitle");
            const slugInput = document.getElementById("PublicSlug");
            if (nameInput) document.getElementById("publishModalName").textContent = nameInput.value.trim();
            if (titleInput) document.getElementById("publishModalRole").textContent = titleInput.value.trim();
            if (slugInput) document.getElementById("publishModalSlug").textContent = "/p/" + (slugInput.value.trim() || "profil");
            openModal("publishConfirmModal");
        });
    }

    // Ö5: Seçili Çalışma Düzenleme Modalı
    document.querySelectorAll("[data-edit-work]").forEach(btn => {
        btn.addEventListener("click", () => {
            document.getElementById("editWorkId").value = btn.getAttribute("data-work-id") || "";
            document.getElementById("editWorkTitle").value = btn.getAttribute("data-work-title") || "";
            document.getElementById("editWorkCategory").value = btn.getAttribute("data-work-category") || "";
            document.getElementById("editWorkDate").value = btn.getAttribute("data-work-date") || "";
            document.getElementById("editWorkSummary").value = btn.getAttribute("data-work-summary") || "";
            openModal("editWorkModal");
        });
    });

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

    // FR-WEB-08 & K5: Antiforgery token ile AI profil önerisi
    const aiBtn = document.getElementById("studioAiSuggestBtn");
    const aiBox = document.getElementById("studioAiResponseBox");
    if (aiBtn && aiBox) {
        aiBtn.addEventListener("click", async () => {
            aiBtn.disabled = true;
            aiBox.hidden = false;
            aiBox.classList.remove("is-error");
            aiBox.textContent = "Öneriler hazırlanıyor...";

            try {
                const tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
                const headers = {};
                if (tokenEl) headers["RequestVerificationToken"] = tokenEl.value;

                const res = await fetch("/Website/SuggestAi", { method: "POST", headers });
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
