import { sendRedirect } from 'h3'
import { completeLogin } from '../../../utils/oidc'

export default defineEventHandler(async event => sendRedirect(event, await completeLogin(event)))
