'use client';



import {LinkButton} from '@/components/ui/Button';export default function LoginButton() {
    return (
        <LinkButton href='/login?callbackUrl=/' variant='outline' className='text-accent border-accent'>
            Login
        </LinkButton>
    );
}
