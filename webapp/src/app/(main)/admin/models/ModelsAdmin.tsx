'use client';

import {useEffect, useState, useTransition} from "react";
import {useRouter} from "next/navigation";
import {Chip} from "@heroui/react";
import {AlertTriangle, Download, Pencil, Plus, Trash2} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";
import {Switch} from "@/components/ui/Switch";
import ConfirmDeleteDialog from "../_components/ConfirmDeleteDialog";
import ModelFormDialog, {type ModelFormSubmit} from "./ModelFormDialog";
import {
    createAdminModel, deleteAdminModel, deleteOllamaModel, listPulls, setDefaultAdminModel, startPull, updateAdminModel,
} from "@/lib/actions/admin-models-actions";
import {formatBytes, hasRunningPull, installedNames, pullFor, pullPercent} from "@/lib/chat/admin-models";
import {addToast} from "@/lib/toast";
import type {AdminModel, ModelPull, OllamaModel} from "@/lib/types/admin-models";

type Pending =
    | {kind: "delete-model"; model: AdminModel}
    | {kind: "delete-weights"; model: AdminModel}
    | {kind: "disable-model"; model: AdminModel};

const PULL_FIRST = "Pull the model first";

export default function ModelsAdmin({models, installed, installedError, initialPulls}: {
    models: AdminModel[];
    installed: OllamaModel[] | null;
    installedError: string | null;
    initialPulls: ModelPull[];
}) {
    const router = useRouter();
    const [isPending, startTransition] = useTransition();
    const [pulls, setPulls] = useState(initialPulls);
    const [formKey, setFormKey] = useState(0);
    const [formOpen, setFormOpen] = useState(false);
    const [editing, setEditing] = useState<AdminModel | null>(null);
    const [pending, setPending] = useState<Pending | null>(null);

    const installedSet = installedNames(installed);
    const running = hasRunningPull(pulls);

    // New server data (after router.refresh) replaces local state.
    const [seenPulls, setSeenPulls] = useState(initialPulls);
    if (seenPulls !== initialPulls) {
        setSeenPulls(initialPulls);
        setPulls(initialPulls);
    }

    // Poll the shared pull progress while any pull is running; refresh the page when the last one ends.
    useEffect(() => {
        if (!running) return;
        const timer = setInterval(async () => {
            const {data} = await listPulls();
            if (!data) return;
            setPulls(data);
            if (!hasRunningPull(data)) router.refresh();
        }, 2000);
        return () => clearInterval(timer);
    }, [running, router]);

    function notify(title: string, description: string | undefined, color: "success" | "danger" | "warning" = "danger") {
        addToast({title, description, color});
    }

    function run(action: () => Promise<{error?: {message: string}} | void>, success?: string) {
        startTransition(async () => {
            const result = await action();
            if (result && result.error) notify("Action failed", result.error.message);
            else {
                if (success) notify(success, undefined, "success");
                router.refresh();
            }
        });
    }

    function openForm(model: AdminModel | null) {
        setEditing(model);
        setFormKey(k => k + 1);
        setFormOpen(true);
    }

    function submitForm({values, pullNow}: ModelFormSubmit) {
        startTransition(async () => {
            const result = editing ? await updateAdminModel(values, editing.revision) : await createAdminModel(values);
            if (result.error) {
                notify(editing ? "Could not save the model" : "Could not add the model", result.error.message);
                return;
            }
            if (!editing && pullNow) {
                const pull = await startPull(values.id);
                if (pull.error) notify("Model added, but the pull did not start", pull.error.message, "warning");
                else setPulls(p => [pull.data!, ...p.filter(x => x.name !== values.id)]);
            }
            setFormOpen(false);
            router.refresh();
        });
    }

    function confirm() {
        if (!pending) return;
        const {kind, model} = pending;
        setPending(null);
        if (kind === "delete-model") run(() => deleteAdminModel(model.id), "Model removed from the catalog");
        if (kind === "delete-weights") run(() => deleteOllamaModel(model.id), "Model weights deleted from Ollama");
        if (kind === "disable-model") run(() => updateAdminModel(toForm(model, {enabled: false}), model.revision));
    }

    return (
        <div className="flex flex-col gap-4">
            <div role="note" className="flex items-start gap-2 rounded-lg bg-content3 px-4 py-3 text-sm text-foreground-700">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden/>
                <p>This list is shared by staging and production. Changes apply to both within about 30 seconds.</p>
            </div>

            {installedError && (
                <p role="alert" className="text-sm text-danger">Could not read Ollama: {installedError}</p>
            )}

            <div className="flex justify-end">
                <Button startContent={<Plus className="h-4 w-4"/>} onPress={() => openForm(null)}>Add model</Button>
            </div>

            <Surface className="overflow-x-auto">
                <table className="w-full min-w-[900px] text-left text-sm">
                    <thead>
                        <tr className="text-foreground-500">
                            {["Model", "Ollama", "Tools", "Visibility", "Enabled", "Default", ""].map(h =>
                                <th key={h} className="px-4 py-3 font-medium">{h}</th>)}
                        </tr>
                    </thead>
                    <tbody>
                        {models.length === 0 ? (
                            <tr><td colSpan={7} className="px-4 py-6 text-center text-foreground-500">No models yet</td></tr>
                        ) : models.map(m => {
                            const pull = pullFor(pulls, m.id);
                            const isInstalled = installedSet.has(m.id);
                            // The server enforces this too; when the Ollama list is unavailable we cannot tell, so do not disable.
                            const notInstalled = installedError === null && !isInstalled;
                            return (
                                <tr key={m.id} className="odd:bg-content3/40">
                                    <td className="px-4 py-3">
                                        <div className="font-medium text-foreground-800">{m.displayName}</div>
                                        <div className="text-xs text-foreground-500">{m.id} · {m.contextWindow.toLocaleString()} tokens</div>
                                    </td>
                                    <td className="px-4 py-3">
                                        {pull?.status === "running" ? (
                                            <PullBar pull={pull}/>
                                        ) : isInstalled ? (
                                            <Chip size="sm" variant="soft" color="success">Installed</Chip>
                                        ) : (
                                            <div className="flex items-center gap-2">
                                                <Chip size="sm" variant="soft" color="warning">
                                                    {pull?.status === "failed" ? "Pull failed" : pull?.status === "interrupted" ? "Interrupted" : "Not installed"}
                                                </Chip>
                                                <Button size="sm" variant="ghost" isDisabled={isPending || installedError !== null}
                                                    startContent={<Download className="h-3.5 w-3.5"/>}
                                                    onPress={() => run(async () => {
                                                        const r = await startPull(m.id);
                                                        if (!r.error && r.data) setPulls(p => [r.data!, ...p.filter(x => x.name !== m.id)]);
                                                        return r;
                                                    })}>Pull</Button>
                                            </div>
                                        )}
                                    </td>
                                    <td className="px-4 py-3">{m.supportsTools ? "Yes" : "No"}</td>
                                    <td className="px-4 py-3">{m.visibility === "all" ? "Everyone" : "Admins only"}</td>
                                    <td className="px-4 py-3">
                                        <span title={!m.enabled && notInstalled ? PULL_FIRST : undefined}>
                                            <Switch
                                                aria-label={`Enable ${m.displayName}`}
                                                isSelected={m.enabled}
                                                isDisabled={isPending || (m.isDefault && m.enabled) || (!m.enabled && notInstalled)}
                                                onValueChange={(on) => on
                                                    ? run(() => updateAdminModel(toForm(m, {enabled: true}), m.revision))
                                                    : setPending({kind: "disable-model", model: m})}
                                            />
                                        </span>
                                    </td>
                                    <td className="px-4 py-3">
                                        <input
                                            type="radio"
                                            name="default-model"
                                            aria-label={`Make ${m.displayName} the default`}
                                            checked={m.isDefault}
                                            disabled={isPending || !m.enabled || m.visibility !== "all" || notInstalled}
                                            title={notInstalled ? PULL_FIRST : undefined}
                                            onChange={() => run(() => setDefaultAdminModel(m.id), "Default model changed")}
                                        />
                                    </td>
                                    <td className="px-4 py-3">
                                        <div className="flex justify-end gap-1">
                                            <Button isIconOnly size="sm" variant="ghost" aria-label={`Edit ${m.displayName}`} onPress={() => openForm(m)}>
                                                <Pencil className="h-4 w-4"/>
                                            </Button>
                                            {isInstalled && !m.enabled && (
                                                <Button size="sm" variant="ghost" isDisabled={isPending}
                                                    onPress={() => setPending({kind: "delete-weights", model: m})}>Delete weights</Button>
                                            )}
                                            <Button isIconOnly size="sm" variant="ghost" aria-label={`Remove ${m.displayName}`}
                                                isDisabled={isPending || m.isDefault}
                                                onPress={() => setPending({kind: "delete-model", model: m})}>
                                                <Trash2 className="h-4 w-4"/>
                                            </Button>
                                        </div>
                                    </td>
                                </tr>
                            );
                        })}
                    </tbody>
                </table>
            </Surface>

            {installed && installed.length > 0 && (
                <p className="text-xs text-foreground-500">
                    Installed in Ollama: {installed.map(m => `${m.name} (${formatBytes(m.size)})`).join(", ")}
                </p>
            )}

            <ModelFormDialog
                key={formKey}
                isOpen={formOpen}
                editing={editing}
                installed={installed ?? []}
                isSaving={isPending}
                onClose={() => setFormOpen(false)}
                onSubmit={submitForm}
            />

            <ConfirmDeleteDialog
                isOpen={pending !== null}
                onClose={() => setPending(null)}
                title={pending?.kind === "delete-weights" ? "Delete model weights?" : pending?.kind === "disable-model" ? "Disable model?" : "Remove model?"}
                isLoading={isPending}
                confirmLabel={pending?.kind === "disable-model" ? "Disable" : "Delete"}
                onConfirm={confirm}
            >
                {pending?.kind === "delete-weights"
                    ? `Deletes ${pending.model.id} from the shared Ollama for staging and production. It must be pulled again to use it.`
                    : pending?.kind === "disable-model"
                        ? `${pending?.model.displayName} disappears from the model selector in staging and production.`
                        : `Removes ${pending?.model.displayName} from the catalog in staging and production. Existing chats keep their history.`}
            </ConfirmDeleteDialog>
        </div>
    );
}

function toForm(m: AdminModel, over: Partial<{enabled: boolean}>) {
    return {
        id: m.id, displayName: m.displayName, contextWindow: m.contextWindow,
        supportsTools: m.supportsTools, enabled: over.enabled ?? m.enabled, visibility: m.visibility,
    };
}

function PullBar({pull}: {pull: ModelPull}) {
    const percent = pullPercent(pull);
    return (
        <div className="w-40" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent} aria-label={`Pulling ${pull.name}`}>
            <div className="h-2 overflow-hidden rounded-full bg-content3">
                <div className="h-full rounded-full bg-primary motion-reduce:transition-none" style={{width: `${percent}%`}}/>
            </div>
            <div className="mt-1 text-xs tabular-nums text-foreground-500">
                {percent}%{pull.total > 0 ? ` · ${formatBytes(pull.completed)} / ${formatBytes(pull.total)}` : ""}
            </div>
        </div>
    );
}
