import {listAdminModels, listOllamaModels, listPulls} from "@/lib/actions/admin-models-actions";
import ModelsAdmin from "./ModelsAdmin";

export default async function AdminModelsPage() {
    const [models, installed, pulls] = await Promise.all([listAdminModels(), listOllamaModels(), listPulls()]);

    if (models.error) {
        return <p className="text-sm text-foreground-600">{models.error.message}</p>;
    }

    return (
        <ModelsAdmin
            models={models.data ?? []}
            installed={installed.data}
            installedError={installed.error?.message ?? null}
            initialPulls={pulls.data ?? []}
        />
    );
}
