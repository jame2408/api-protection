import { sendRedirect } from 'h3'
import { endIdpSession } from '../../../utils/oidc'

export default defineEventHandler(async event => sendRedirect(event, await endIdpSession(event)))
