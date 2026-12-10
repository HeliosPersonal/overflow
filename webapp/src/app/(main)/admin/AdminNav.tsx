'use client';

import {usePathname, useRouter} from "next/navigation";
import {Users, Shield, Activity, Cpu} from "lucide-react";
import {Tabs} from '@heroui/react';

const tabs = [
    {key: '/admin/users', label: 'Users', icon: Users},
    {key: '/admin/models', label: 'Models', icon: Cpu},
    {key: '/admin/stats', label: 'Stats', icon: Activity},
];

export default function AdminNav() {
    const pathname = usePathname();
    const router = useRouter();

    const activeTab = tabs.find(t => pathname.startsWith(t.key))?.key ?? tabs[0].key;

    return (
        <div className="flex items-center gap-4 pt-4">
            <div className="flex items-center gap-2 text-foreground-800">
                <Shield className="h-5 w-5 text-primary"/>
                <h1 className="text-xl font-bold">Admin Panel</h1>
            </div>
            <Tabs
                selectedKey={activeTab}
                onSelectionChange={(key) => router.push(String(key))}
                variant="secondary"
            >
                <Tabs.ListContainer>
                    <Tabs.List aria-label="Admin sections" className="gap-4">
                        {tabs.map(({key, label, icon: Icon}) => (
                            <Tabs.Tab key={key} id={key} className="pb-3">
                                <div className="flex items-center gap-2">
                                    <Icon className="h-4 w-4"/>
                                    <span>{label}</span>
                                </div>
                                <Tabs.Indicator/>
                            </Tabs.Tab>
                        ))}
                    </Tabs.List>
                </Tabs.ListContainer>
            </Tabs>
        </div>
    );
}

