'use client';



import {LinkButton} from '@/components/ui/Button';export default function RegisterButton() {
    return (
        <LinkButton href='/signup?callbackUrl=/'>
            Register
        </LinkButton>
    );
}
